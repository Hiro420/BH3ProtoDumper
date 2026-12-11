using Mono.Cecil;

namespace BH3ProtoDumper.Dumping;

public sealed class NativeProtoTagResolver
{
    private readonly Func<TypeDefinition, IReadOnlyDictionary<FieldDefinition, int>> _analyzeWriter;
    private readonly Dictionary<TypeDefinition, IReadOnlyDictionary<FieldDefinition, int>> _cache = new();

    public NativeProtoTagResolver(Func<TypeDefinition, IReadOnlyDictionary<FieldDefinition, int>> analyzeWriter)
    {
        _analyzeWriter = analyzeWriter;
    }

    public int? Resolve(FieldDefinition field)
    {
        var type = field.DeclaringType;

        if (!_cache.TryGetValue(type, out var tags))
        {
            tags = _analyzeWriter(type);
            _cache.Add(type, tags);
        }

        return tags.TryGetValue(field, out int tag) ? tag : null;
    }
}