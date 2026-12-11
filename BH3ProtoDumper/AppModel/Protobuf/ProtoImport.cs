namespace BH3ProtoDumper.AppModel.Protobuf;

public enum ProtoImportKind
{
    Normal,
    Public,
    Weak
}

public sealed record ProtoImport(string Path, ProtoImportKind Kind = ProtoImportKind.Normal);
