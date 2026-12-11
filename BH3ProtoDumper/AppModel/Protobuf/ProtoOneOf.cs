namespace BH3ProtoDumper.AppModel.Protobuf;

public sealed record ProtoOneOf(string Name)
{
    public List<ProtoField> Fields { get; } = [];
}
