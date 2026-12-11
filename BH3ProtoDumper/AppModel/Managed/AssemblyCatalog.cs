using Mono.Cecil;

namespace BH3ProtoDumper.AppModel.Managed;

public sealed class AssemblyCatalog : IDisposable
{
    private readonly CatalogAssemblyResolver _resolver;
    private readonly ILookup<string, TypeModel> _typesByName;
    private bool _disposed;

    public IReadOnlyList<AssemblyModel> Assemblies { get; }
    public IReadOnlyList<TypeModel> Types { get; }
    public IReadOnlyList<string> SkippedFiles { get; }

    private AssemblyCatalog(List<AssemblyModel> assemblies, List<string> skippedFiles, CatalogAssemblyResolver resolver)
    {
        _resolver = resolver;
        Assemblies = assemblies.AsReadOnly();
        SkippedFiles = skippedFiles.AsReadOnly();

        Types = assemblies
            .SelectMany(assembly => assembly.Definition.Modules
                .SelectMany(module => EnumerateTypes(module.Types))
                .Select(type => new TypeModel(assembly, type)))
            .ToList()
            .AsReadOnly();

        _typesByName = Types.ToLookup(type => type.FullName, StringComparer.Ordinal);
    }

    public static AssemblyCatalog Load(string directory)
    {
        string root = Path.GetFullPath(directory);

        var paths = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(IsAssemblyFile)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        var resolver = new CatalogAssemblyResolver();
        var assemblies = new List<AssemblyModel>();
        var skippedFiles = new List<string>();

        try
        {
            foreach (string path in paths)
            {
                AssemblyDefinition definition;

                try
                {
                    definition = AssemblyDefinition.ReadAssembly(path, new ReaderParameters
                    {
                        AssemblyResolver = resolver,
                        ReadingMode = ReadingMode.Deferred,
                        InMemory = true,
                        ReadSymbols = false
                    });
                }
                catch (BadImageFormatException)
                {
                    skippedFiles.Add(path);
                    continue;
                }

                assemblies.Add(new AssemblyModel(path, definition));
                resolver.Register(definition);
            }

            return new AssemblyCatalog(assemblies, skippedFiles, resolver);
        }
        catch
        {
            foreach (var assembly in assemblies)
                assembly.Definition.Dispose();

            resolver.Dispose();
            throw;
        }
    }

    public IEnumerable<TypeModel> FindTypes(string fullName)
    {
        return _typesByName[fullName];
    }

    public IEnumerable<TypeModel> FindImplementations(string interfaceFullName, string? namespaceName = null)
    {
        return Types.Where(type =>
            type.Definition.IsClass &&
            !type.Definition.IsValueType &&
            (namespaceName == null || type.Namespace == namespaceName) &&
            type.ImplementsInterface(interfaceFullName)
        );
    }

    private static bool IsAssemblyFile(string path)
    {
        string extension = Path.GetExtension(path);

        return extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) || extension.Equals(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<TypeDefinition> EnumerateTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var type in types)
        {
            yield return type;

            foreach (var nestedType in EnumerateTypes(type.NestedTypes))
                yield return nestedType;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        foreach (var assembly in Assemblies)
            assembly.Definition.Dispose();

        _resolver.Dispose();
    }
}
