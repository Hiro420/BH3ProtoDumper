using BH3ProtoDumper.AppModel.Managed;
using BH3ProtoDumper.AppModel.Protobuf;
using BH3ProtoDumper.Disassembler;
using Iced.Intel;

namespace BH3ProtoDumper.AppModel;

public sealed class ApplicationModel : IDisposable
{
    public string UserAssemblyPath { get; }
    public AssemblyCatalog Managed { get; }
    public ProtoSchema Protobuf { get; } = new();
    public X86Disassembler Disassembler { get; } = new();
    public IReadOnlyList<TypeModel> ProtobufTypes { get; }
    public ByteArrayCodeReader CodeReader { get; private set; }

    public ApplicationModel(string userAssemblyPath, AssemblyCatalog assemblies)
    {
        UserAssemblyPath = userAssemblyPath;
        Managed = assemblies;

        CodeReader = new ByteArrayCodeReader(File.ReadAllBytes(userAssemblyPath));

        ProtobufTypes = assemblies
            .FindImplementations("ProtoBuf.IExtensible", "proto")
            .ToList()
            .AsReadOnly();
    }

    public static ApplicationModel Load(string userAssemblyPath, string directory)
    {
        string path = Path.GetFullPath(userAssemblyPath);

        if (!File.Exists(path))
            throw new FileNotFoundException("User assembly does not exist.", path);

        var assemblies = AssemblyCatalog.Load(directory);

        try
        {
            return new ApplicationModel(path, assemblies);
        }
        catch
        {
            assemblies.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Managed.Dispose();
    }
}
