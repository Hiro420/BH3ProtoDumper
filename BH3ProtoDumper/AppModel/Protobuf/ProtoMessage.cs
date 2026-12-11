namespace BH3ProtoDumper.AppModel.Protobuf;

public sealed record ProtoMessage(string Name) : ProtoDeclaration(Name)
{
    public List<ProtoField> Fields { get; } = [];
    public List<ProtoOneOf> OneOfs { get; } = [];
    public List<ProtoDeclaration> Declarations { get; } = [];
}
