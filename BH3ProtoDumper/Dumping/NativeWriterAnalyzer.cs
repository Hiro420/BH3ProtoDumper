using Iced.Intel;

namespace BH3ProtoDumper.Dumping;

internal sealed class NativeWriterAnalyzer
{
    private enum ValueKind
    {
        Unknown,
        Message,
        Field,
        Constant,
        Stack
    }

    private readonly record struct Value(ValueKind Kind, long Data = 0);

    private sealed class State
    {
        public Dictionary<Register, Value> Registers { get; } = new();
        public Dictionary<long, Value> Stack { get; } = new();
        public int? PendingTag { get; set; }
        public uint? PendingField { get; set; }
        public uint? ComparedField { get; set; }
        public Dictionary<ulong, uint> Guards { get; } = new();

        public State Clone()
        {
            State state = new() { PendingTag = PendingTag, PendingField = PendingField, ComparedField = ComparedField };

            foreach (var entry in Guards)
                state.Guards.Add(entry.Key, entry.Value);

            foreach (var entry in Registers)
                state.Registers.Add(entry.Key, entry.Value);

            foreach (var entry in Stack)
                state.Stack.Add(entry.Key, entry.Value);

            return state;
        }

        public bool Merge(State other)
        {
            bool changed = false;

            if (PendingTag.HasValue && PendingTag != other.PendingTag)
            {
                PendingTag = null;
                changed = true;
            }

            changed |= Intersect(Registers, other.Registers);
            changed |= Intersect(Stack, other.Stack);
            changed |= Intersect(Guards, other.Guards);
            if (PendingField.HasValue && PendingField != other.PendingField)
            {
                PendingField = null;
                changed = true;
            }
            if (ComparedField.HasValue && ComparedField != other.ComparedField)
            {
                ComparedField = null;
                changed = true;
            }
            return changed;
        }

        private static bool Intersect<TKey, TValue>(Dictionary<TKey, TValue> target, Dictionary<TKey, TValue> other) where TKey : notnull
        {
            bool changed = false;

            foreach (TKey key in target.Keys.ToArray())
            {
                if (!other.TryGetValue(key, out TValue? value) || !EqualityComparer<TValue>.Default.Equals(target[key], value))
                    changed |= target.Remove(key);
            }

            return changed;
        }

        public Value Read(Register register) => Registers.GetValueOrDefault(register.GetFullRegister());

        public void Write(Register register, Value value)
        {
            register = register.GetFullRegister();

            if (value.Kind == ValueKind.Unknown)
                Registers.Remove(register);
            else
                Registers[register] = value;
        }

        public void WriteStack(long offset, Value value)
        {
            if (value.Kind == ValueKind.Unknown)
                Stack.Remove(offset);
            else
                Stack[offset] = value;
        }
    }

    private static readonly Register[] ArgumentRegisters = [Register.RCX, Register.RDX, Register.R8, Register.R9];
    private static readonly Register[] FloatArgumentRegisters = [Register.XMM0, Register.XMM1, Register.XMM2, Register.XMM3];
    private static readonly Register[] VolatileRegisters =
    [
        Register.RAX, Register.RCX, Register.RDX, Register.R8, Register.R9, Register.R10, Register.R11,
        Register.XMM0, Register.XMM1, Register.XMM2, Register.XMM3, Register.XMM4, Register.XMM5
    ];

    private readonly HashSet<uint> _offsets;
    private readonly Func<ulong, NativeProtoCall?> _resolveCall;
    private readonly InstructionInfoFactory _instructionInfo = new();

    public NativeWriterAnalyzer(IEnumerable<uint> offsets, Func<ulong, NativeProtoCall?> resolveCall)
    {
        _offsets = offsets.ToHashSet();
        _resolveCall = resolveCall;
    }

    public HashSet<(uint Offset, int Tag)> Analyze(IReadOnlyList<Instruction> instructions, ulong entry, bool isStatic)
    {
        HashSet<(uint Offset, int Tag)> tags = new();
        Dictionary<ulong, Instruction> byAddress = instructions.ToDictionary(instruction => instruction.IP);
        Dictionary<ulong, HashSet<ulong>> guardRegions = new();
        if (!byAddress.ContainsKey(entry))
            return tags;

        State initial = new();
        initial.Write(isStatic ? Register.RCX : Register.RDX, new Value(ValueKind.Message));
        initial.Write(Register.RSP, new Value(ValueKind.Stack));

        Dictionary<ulong, State> states = new() { [entry] = initial };
        Queue<ulong> pending = new();
        HashSet<ulong> queued = new() { entry };
        pending.Enqueue(entry);

        void Propagate(ulong ip, State state)
        {
            if (!byAddress.ContainsKey(ip))
                return;

            state = state.Clone();
            foreach (ulong guard in state.Guards.Keys.ToArray())
                if (!guardRegions[guard].Contains(ip))
                    state.Guards.Remove(guard);

            if (states.TryGetValue(ip, out State? previous))
            {
                if (!previous.Merge(state))
                    return;
            }
            else
                states.Add(ip, state.Clone());

            if (queued.Add(ip))
                pending.Enqueue(ip);
        }

        while (pending.TryDequeue(out ulong ip))
        {
            queued.Remove(ip);
            Instruction instruction = byAddress[ip];
            State state = states[ip].Clone();

            if (instruction.FlowControl == FlowControl.Call ||
                (instruction.FlowControl == FlowControl.UnconditionalBranch && !byAddress.ContainsKey(instruction.NearBranchTarget)))
            {
                HandleCall(state, _resolveCall(instruction.NearBranchTarget), tags);
            }
            else if (instruction.FlowControl == FlowControl.IndirectCall)
                HandleCall(state, null, tags);
            else
                Execute(state, instruction);

            switch (instruction.FlowControl)
            {
                case FlowControl.ConditionalBranch:
                    if (instruction.ConditionCode != ConditionCode.None && state.ComparedField is uint field)
                    {
                        if (!guardRegions.ContainsKey(ip))
                        {
                            HashSet<ulong> region = Reachable(instruction.NearBranchTarget, ip);
                            HashSet<ulong> fallthrough = Reachable(instruction.NextIP, ip);
                            if (region.Concat(fallthrough).Any(address => byAddress[address].FlowControl == FlowControl.IndirectBranch))
                                region.Clear();
                            else
                                region.SymmetricExceptWith(fallthrough);
                            guardRegions.Add(ip, region);
                        }
                        state.Guards[ip] = field;
                    }
                    Propagate(instruction.NearBranchTarget, state);
                    Propagate(instruction.NextIP, state);
                    break;

                case FlowControl.UnconditionalBranch:
                    Propagate(instruction.NearBranchTarget, state);
                    break;

                case FlowControl.Next:
                case FlowControl.Call:
                case FlowControl.IndirectCall:
                    Propagate(instruction.NextIP, state);
                    break;
            }
        }

        return tags;

        HashSet<ulong> Reachable(ulong start, ulong branch)
        {
            HashSet<ulong> visited = new();
            Stack<ulong> work = new();
            work.Push(start);
            while (work.TryPop(out ulong address))
            {
                if (address == branch || !byAddress.TryGetValue(address, out Instruction next) || !visited.Add(address))
                    continue;
                if (next.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch)
                    work.Push(next.NearBranchTarget);
                if (next.FlowControl is FlowControl.Next or FlowControl.Call or FlowControl.IndirectCall or FlowControl.ConditionalBranch)
                    work.Push(next.NextIP);
            }
            return visited;
        }
    }

    private void HandleCall(State state, NativeProtoCall? call, HashSet<(uint Offset, int Tag)> tags)
    {
        Value result = default;
        bool floatingResult = false;

        if (call is { } target)
        {
            Value value = ReadArgument(state, target.ValueArgument, target.IsFloatingPoint && target.Kind != NativeProtoCallKind.FieldAccessor);
            int? tag = target.TagArgument < 0 ? state.PendingTag : GetTag(ReadArgument(state, target.TagArgument));

            switch (target.Kind)
            {
                case NativeProtoCallKind.Header:
                    state.PendingTag = tag;
                    uint[] guardedFields = state.Guards.Values.Distinct().ToArray();
                    state.PendingField = guardedFields.Length == 1 ? guardedFields[0] : null;
                    break;

                case NativeProtoCallKind.Value:
                case NativeProtoCallKind.TaggedValue:
                case NativeProtoCallKind.StartSubItem:
                    if (tag.HasValue && value.Kind == ValueKind.Field)
                    {
                        tags.Add(((uint)value.Data, tag.Value));
                        state.PendingTag = null;
                    }
                    else if (tag.HasValue && target.TagArgument < 0 && state.PendingField is uint guarded &&
                        target.Kind != NativeProtoCallKind.StartSubItem && value.Kind is ValueKind.Constant or ValueKind.Unknown)
                    {
                        tags.Add((guarded, tag.Value));
                        state.PendingTag = null;
                    }
                    else if (target.Kind != NativeProtoCallKind.StartSubItem)
                        state.PendingTag = null;
                    if (!state.PendingTag.HasValue)
                        state.PendingField = null;
                    break;

                case NativeProtoCallKind.FieldAccessor:
                    if (value.Kind == ValueKind.Field)
                    {
                        result = value;
                        floatingResult = target.IsFloatingPoint;
                    }
                    break;

                case NativeProtoCallKind.EndSubItem:
                    state.PendingTag = null;
                    state.PendingField = null;
                    break;
            }
        }

        foreach (Register register in VolatileRegisters)
            state.Write(register, default);

        state.ComparedField = null;

        if (state.Read(Register.RSP) is { Kind: ValueKind.Stack } stack)
        {
            foreach (long offset in state.Stack.Keys.Where(offset => offset >= stack.Data && offset < stack.Data + 0x20).ToArray())
                state.Stack.Remove(offset);
        }

        state.Write(floatingResult ? Register.XMM0 : Register.RAX, result);
    }

    private static Value ReadArgument(State state, int index, bool floatingPoint = false)
    {
        if (index < 0)
            return default;

        if (index < 4)
            return state.Read(floatingPoint ? FloatArgumentRegisters[index] : ArgumentRegisters[index]);

        Value stack = state.Read(Register.RSP);
        return stack.Kind == ValueKind.Stack ? state.Stack.GetValueOrDefault(stack.Data + 0x20 + (index - 4) * 8) : default;
    }

    private static int? GetTag(Value value)
    {
        if (value.Kind != ValueKind.Constant || value.Data < 1 || value.Data > 536870911 || value.Data is >= 19000 and <= 19999)
            return null;

        return (int)value.Data;
    }

    private void Execute(State state, Instruction instruction)
    {
        if (instruction.Mnemonic == Mnemonic.Push)
        {
            Value value = ReadOperand(state, instruction, 0);
            Value stack = state.Read(Register.RSP);
            if (stack.Kind == ValueKind.Stack)
            {
                stack = stack with { Data = stack.Data - 8 };
                state.Write(Register.RSP, stack);
                state.WriteStack(stack.Data, value);
            }
            return;
        }

        if (instruction.Mnemonic == Mnemonic.Pop)
        {
            Value stack = state.Read(Register.RSP);
            Value value = stack.Kind == ValueKind.Stack ? state.Stack.GetValueOrDefault(stack.Data) : default;
            if (stack.Kind == ValueKind.Stack)
            {
                state.Stack.Remove(stack.Data);
                state.Write(Register.RSP, stack with { Data = stack.Data + 8 });
            }
            StoreOperand(state, instruction, value);
            return;
        }

        Value destination = instruction.OpCount > 0 ? ReadOperand(state, instruction, 0) : default;
        Value source = instruction.OpCount > 1 ? ReadOperand(state, instruction, 1) : default;
        if (instruction.RflagsModified != RflagsBits.None)
        {
            state.ComparedField = null;
            if (instruction.Mnemonic is Mnemonic.Cmp or Mnemonic.Test)
            {
                if (destination.Kind == ValueKind.Field && (source.Kind == ValueKind.Constant || source == destination))
                    state.ComparedField = (uint)destination.Data;
                else if (source.Kind == ValueKind.Field && destination.Kind == ValueKind.Constant)
                    state.ComparedField = (uint)source.Data;
            }
        }
        Value result = default;
        bool tracked = instruction.Mnemonic switch
        {
            Mnemonic.Mov or Mnemonic.Movzx or Mnemonic.Movsx or Mnemonic.Movsxd or Mnemonic.Movss or Mnemonic.Movsd or
                Mnemonic.Movd or Mnemonic.Movq or Mnemonic.Movaps or Mnemonic.Movups or Mnemonic.Movdqa or Mnemonic.Movdqu => true,
            Mnemonic.Lea or Mnemonic.Add or Mnemonic.Sub or Mnemonic.Xor => instruction.OpCount == 2,
            _ => false
        };

        if (tracked)
        {
            result = instruction.Mnemonic switch
            {
                Mnemonic.Lea => AddressOf(state, instruction),
                Mnemonic.Add or Mnemonic.Sub => Add(destination, source, instruction.Mnemonic == Mnemonic.Sub),
                Mnemonic.Xor => instruction.Op0Kind == OpKind.Register && instruction.Op1Kind == OpKind.Register &&
                    instruction.Op0Register == instruction.Op1Register ? new Value(ValueKind.Constant) : default,
                _ => source
            };

            if (instruction.Op0Kind == OpKind.Register && instruction.Op0Register.GetSize() < 4 && result.Kind == ValueKind.Constant)
                result = default;
        }

        ref readonly InstructionInfo info = ref _instructionInfo.GetInfo(instruction);
        Value memoryAddress = instruction.OpCount > 0 && instruction.Op0Kind == OpKind.Memory ? AddressOf(state, instruction) : default;

        foreach (UsedRegister register in info.GetUsedRegisters())
        {
            if (register.Access is OpAccess.Write or OpAccess.CondWrite or OpAccess.ReadWrite or OpAccess.ReadCondWrite)
                state.Write(register.Register, default);
        }

        if (tracked)
        {
            if (instruction.Op0Kind == OpKind.Register)
                state.Write(instruction.Op0Register, result);
            else if (memoryAddress.Kind == ValueKind.Stack)
                state.WriteStack(memoryAddress.Data, result);
        }
        else if (memoryAddress.Kind == ValueKind.Stack && info.Op0Access is OpAccess.Write or OpAccess.CondWrite or OpAccess.ReadWrite or OpAccess.ReadCondWrite)
            state.WriteStack(memoryAddress.Data, default);
    }

    private static Value Add(Value destination, Value source, bool subtract)
    {
        if (source.Kind != ValueKind.Constant)
            return default;

        if (destination.Kind is ValueKind.Message or ValueKind.Stack or ValueKind.Constant)
            return destination with { Data = unchecked(destination.Data + (subtract ? -source.Data : source.Data)) };

        return destination.Kind == ValueKind.Field ? destination : default;
    }

    private Value ReadOperand(State state, Instruction instruction, int index)
    {
        OpKind kind = instruction.GetOpKind(index);

        if (kind == OpKind.Register)
            return state.Read(instruction.GetOpRegister(index));

        if (kind is OpKind.Immediate8 or OpKind.Immediate8_2nd or OpKind.Immediate16 or OpKind.Immediate32 or OpKind.Immediate64 or
            OpKind.Immediate8to16 or OpKind.Immediate8to32 or OpKind.Immediate8to64 or OpKind.Immediate32to64)
            return new Value(ValueKind.Constant, unchecked((long)instruction.GetImmediate(index)));

        if (kind != OpKind.Memory)
            return default;

        Value address = AddressOf(state, instruction);

        return address.Kind switch
        {
            ValueKind.Stack => state.Stack.GetValueOrDefault(address.Data),
            ValueKind.Field => address,
            _ => default
        };
    }

    private Value AddressOf(State state, Instruction instruction)
    {
        Value baseValue = state.Read(instruction.MemoryBase);
        if (baseValue.Kind == ValueKind.Field)
            return baseValue;

        if (baseValue.Kind is not (ValueKind.Message or ValueKind.Stack))
            return default;

        long displacement = unchecked((long)instruction.MemoryDisplacement64);
        if (instruction.MemoryIndex != Register.None)
        {
            Value index = state.Read(instruction.MemoryIndex);
            if (index.Kind != ValueKind.Constant)
                return default;

            displacement += index.Data * instruction.MemoryIndexScale;
        }

        long offset = baseValue.Data + displacement;
        if (baseValue.Kind == ValueKind.Stack)
            return new Value(ValueKind.Stack, offset);

        if (offset >= 0 && offset <= uint.MaxValue && _offsets.Contains((uint)offset))
            return new Value(ValueKind.Field, offset);

        return new Value(ValueKind.Message, offset);
    }

    private void StoreOperand(State state, Instruction instruction, Value value)
    {
        if (instruction.Op0Kind == OpKind.Register)
            state.Write(instruction.Op0Register, value);
        else if (instruction.Op0Kind == OpKind.Memory && AddressOf(state, instruction) is { Kind: ValueKind.Stack } stack)
            state.WriteStack(stack.Data, value);
    }
}
