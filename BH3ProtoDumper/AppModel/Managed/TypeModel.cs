using Mono.Cecil;

namespace BH3ProtoDumper.AppModel.Managed;

public sealed record TypeModel(AssemblyModel Assembly, TypeDefinition Definition)
{
    public string Name => Definition.Name;
    public string FullName => Definition.FullName;
    public ModuleDefinition Module => Definition.Module;

    public string Namespace
    {
        get
        {
            TypeReference type = Definition;

            while (type.DeclaringType is { } declaringType)
                type = declaringType;

            return type.Namespace;
        }
    }

    public bool ImplementsInterface(string interfaceFullName)
    {
        return ImplementsInterface(Definition, interfaceFullName, new HashSet<TypeDefinition>());
    }

    private static bool ImplementsInterface(
        TypeDefinition type,
        string interfaceFullName,
        HashSet<TypeDefinition> visited)
    {
        if (!visited.Add(type))
            return false;

        foreach (var implementation in type.Interfaces)
        {
            if (implementation.InterfaceType.FullName == interfaceFullName)
                return true;
        }

        foreach (var implementation in type.Interfaces)
        {
            var definition = TryResolve(implementation.InterfaceType);

            if (definition != null && ImplementsInterface(definition, interfaceFullName, visited))
                return true;
        }

        var baseType = TryResolve(type.BaseType);
        return baseType != null && ImplementsInterface(baseType, interfaceFullName, visited);
    }

    private static TypeDefinition? TryResolve(TypeReference? reference)
    {
        try
        {
            return reference?.Resolve();
        }
        catch (AssemblyResolutionException)
        {
            return null;
        }
    }
}
