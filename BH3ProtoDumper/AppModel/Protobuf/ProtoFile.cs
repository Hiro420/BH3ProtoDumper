namespace BH3ProtoDumper.AppModel.Protobuf;

public enum ProtoSyntax
{
    Proto2,
    Proto3
}

public sealed record ProtoFile(string Name, string? Package = null, ProtoSyntax Syntax = ProtoSyntax.Proto3)
{
    public List<ProtoImport> Imports { get; } = [];
    public List<ProtoDeclaration> Declarations { get; } = [];
}
