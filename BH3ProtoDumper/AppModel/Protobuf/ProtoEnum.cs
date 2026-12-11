namespace BH3ProtoDumper.AppModel.Protobuf;

public sealed record ProtoEnum(string Name) : ProtoDeclaration(Name)
{
    public List<ProtoEnumValue> Values { get; } = [];
}

public sealed record ProtoEnumValue(string Name, int Number);
