using Iced.Intel;

namespace BH3ProtoDumper.Disassembler;

public sealed class X86Disassembler
{
    public DisassemblyBlock Decode(ByteArrayCodeReader codeReader, long offset, ulong instructionPointer, int bitness = 64, int maxByteCount = 0x10000)
    {
        if (bitness is not (16 or 32 or 64))
            throw new ArgumentOutOfRangeException(nameof(bitness));

        if (offset < 0 || offset > codeReader.Count)
            throw new ArgumentOutOfRangeException(nameof(offset));

        if (maxByteCount < 0)
            throw new ArgumentOutOfRangeException(nameof(maxByteCount));

        int length = (int)Math.Min(maxByteCount, codeReader.Count - offset);
        ulong end = instructionPointer + (ulong)length;
        var decoder = Decoder.Create(bitness, codeReader);
        var instructions = new SortedDictionary<ulong, Instruction>();
        var pending = new Queue<ulong>();
        pending.Enqueue(instructionPointer);

        bool InRange(ulong ip) => ip >= instructionPointer && ip < end;

        while (pending.TryDequeue(out ulong ip))
        {
            if (!InRange(ip) || instructions.ContainsKey(ip))
                continue;

            codeReader.Position = checked((int)(offset + (long)(ip - instructionPointer)));
            decoder.IP = ip;

            while (InRange(decoder.IP) && !instructions.ContainsKey(decoder.IP) && codeReader.CanReadByte)
            {
                decoder.Decode(out Instruction instruction);

                if (instruction.NextIP > end)
                    break;

                instructions.Add(instruction.IP, instruction);

                switch (instruction.FlowControl)
                {
                    case FlowControl.ConditionalBranch:
                        pending.Enqueue(instruction.NearBranchTarget);
                        continue;

                    case FlowControl.UnconditionalBranch:
                        pending.Enqueue(instruction.NearBranchTarget);
                        break;

                    case FlowControl.Next:
                    case FlowControl.Call:
                    case FlowControl.IndirectCall:
                        continue;
                }

                break;
            }
        }

        int byteCount = instructions.Count == 0 ? 0 : checked((int)(instructions.Values.Last().NextIP - instructionPointer));
        return new DisassemblyBlock(instructionPointer, bitness, byteCount, instructions.Values.ToList().AsReadOnly());
    }
}
