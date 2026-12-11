using Mono.Cecil;

namespace BH3ProtoDumper.AppModel.Managed;

public sealed class AssemblyModel
{
    public string FilePath { get; }
    public AssemblyDefinition Definition { get; }
    public string Name => Definition.Name.Name;
    public string FullName => Definition.Name.FullName;

    public AssemblyModel(string filePath, AssemblyDefinition definition)
    {
        FilePath = filePath;
        Definition = definition;
    }
}
