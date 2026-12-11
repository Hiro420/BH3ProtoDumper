namespace BH3ProtoDumper.AppModel.Protobuf;

public abstract record ProtoType;

public sealed record ProtoScalarType(ProtoScalar Kind) : ProtoType;

public sealed record ProtoNamedType(string Name) : ProtoType;

public sealed record ProtoMapType(ProtoScalar Key, ProtoType Value) : ProtoType;

public enum ProtoScalar
{
    Double,
    Float,
    Int32,
    Int64,
    UInt32,
    UInt64,
    SInt32,
    SInt64,
    Fixed32,
    Fixed64,
    SFixed32,
    SFixed64,
    Bool,
    String,
    Bytes
}
