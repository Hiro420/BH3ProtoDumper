using Iced.Intel;

namespace BH3ProtoDumper.Disassembler;

public sealed record DisassemblyBlock(ulong InstructionPointer, int Bitness, int ByteCount, IReadOnlyList<Instruction> Instructions)
{
    public int InvalidInstructionCount => Instructions.Count(instruction => instruction.Code == Code.INVALID);
    public bool IsValid => InvalidInstructionCount == 0;
}
