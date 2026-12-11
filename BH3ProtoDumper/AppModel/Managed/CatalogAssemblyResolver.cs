using Mono.Cecil;

namespace BH3ProtoDumper.AppModel.Managed;

internal sealed class CatalogAssemblyResolver : IAssemblyResolver
{
    private readonly Dictionary<string, AssemblyDefinition> _assemblies = new(StringComparer.Ordinal);

    public void Register(AssemblyDefinition assembly)
    {
        _assemblies.TryAdd(assembly.Name.FullName, assembly);
    }

    public AssemblyDefinition Resolve(AssemblyNameReference name)
    {
        if (_assemblies.TryGetValue(name.FullName, out var assembly))
            return assembly;

        throw new AssemblyResolutionException(name);
    }

    public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
    {
        return Resolve(name);
    }

    public void Dispose()
    {
        _assemblies.Clear();
    }
}
