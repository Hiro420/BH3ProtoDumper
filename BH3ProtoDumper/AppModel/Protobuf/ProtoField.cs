namespace BH3ProtoDumper.AppModel.Protobuf;

public enum ProtoFieldLabel
{
    Singular,
    Optional,
    Required,
    Repeated
}

public sealed record ProtoField(string Name, int Number, ProtoType Type, ProtoFieldLabel Label = ProtoFieldLabel.Singular);
