using BH3ProtoDumper.AppModel.Managed;
using BH3ProtoDumper.AppModel.Protobuf;
using Mono.Cecil;

namespace BH3ProtoDumper.Dumping;

public sealed class ManagedProtoSchemaReader
{
    public ProtoSchema Read(AssemblyCatalog assemblies, Func<FieldDefinition, int?> tagResolver)
    {
        return new Reader(tagResolver).Read(assemblies.Types.Select(type => type.Definition));
    }

    private sealed class Reader
    {
        private const string ExtensibleInterface = "ProtoBuf.IExtensible";
        private const string ExtensionInterface = "ProtoBuf.IExtension";

        private readonly Func<FieldDefinition, int?> _tagResolver;
        private readonly Dictionary<TypeDefinition, Declaration> _declarations = new();
        private readonly Dictionary<string, ProtoFile> _files = new(StringComparer.Ordinal);
        private readonly HashSet<string> _names = new(StringComparer.Ordinal);
        private readonly Queue<TypeDefinition> _pending = new();

        private sealed record Declaration(ProtoFile File, ProtoDeclaration Model, string FullName);

        public Reader(Func<FieldDefinition, int?> tagResolver)
        {
            _tagResolver = tagResolver ?? throw new ArgumentNullException(nameof(tagResolver));
        }

        public ProtoSchema Read(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                if (IsContract(type))
                    Declare(type);
            }

            while (_pending.TryDequeue(out var type))
                Populate(type, _declarations[type]);

            var schema = new ProtoSchema();
            schema.Files.AddRange(_files.Values.OrderBy(file => file.Name, StringComparer.Ordinal));
            return schema;
        }

        private Declaration Declare(TypeDefinition type)
        {
            if (_declarations.TryGetValue(type, out var existing))
                return existing;

            if (!type.IsEnum && !IsContract(type))
                throw new InvalidDataException($"'{type.FullName}' has no protobuf contract.");

            if (type.HasGenericParameters || type.IsInterface || (type.IsAbstract && type.IsSealed))
                throw new InvalidDataException($"Unsupported contract '{type.FullName}'.");

            string name = type.Name;
            Declaration? parent = null;

            if (type.DeclaringType is { } declaringType && IsContract(declaringType) && !declaringType.IsEnum)
                parent = Declare(declaringType);
            else if (type.IsNested)
                name = FlattenName(type, name);

            ValidateIdentifier(name);

            ProtoFile file = parent?.File ?? GetFile(GetNamespace(type));
            string fullName = parent != null
                ? parent.FullName + "." + name
                : "." + (string.IsNullOrEmpty(file.Package) ? name : file.Package + "." + name);

            if (!_names.Add(fullName))
                throw new InvalidDataException($"Duplicate protobuf declaration '{fullName}'.");

            ProtoDeclaration model = type.IsEnum ? new ProtoEnum(name) : new ProtoMessage(name);

            if (parent?.Model is ProtoMessage message)
                message.Declarations.Add(model);
            else
                file.Declarations.Add(model);

            var declaration = new Declaration(file, model, fullName);
            _declarations.Add(type, declaration);
            _pending.Enqueue(type);
            return declaration;
        }

        private void Populate(TypeDefinition type, Declaration declaration)
        {
            if (declaration.Model is ProtoEnum enumeration)
            {
                foreach (var field in type.Fields)
                {
                    if (!field.IsLiteral || !field.HasConstant)
                        continue;

                    string name = field.Name;
                    ValidateIdentifier(name);

                    int number = Convert.ToInt32(field.Constant);
                    enumeration.Values.Add(new ProtoEnumValue(name, number));
                }

                if (enumeration.Values.Count == 0)
                    throw new InvalidDataException($"Enum '{type.FullName}' has no declared values.");

                return;
            }

            foreach (var nested in type.NestedTypes)
            {
                if (nested.IsEnum || IsContract(nested))
                    Declare(nested);
            }

            var target = (ProtoMessage)declaration.Model;
            var numbers = new HashSet<int>();
            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (var field in type.Fields)
            {
                if (field.IsStatic || field.IsLiteral)
                    continue;

                if (field.FieldType.FullName == ExtensionInterface)
                    continue;

                int? tag = GetFieldTag(field);

                if (!tag.HasValue)
                    continue;

                int number = tag.Value;

                if (number < 1 || number > 536870911 ||
                    number is >= 19000 and <= 19999 || !numbers.Add(number))
                {
                    throw new InvalidDataException($"Invalid or duplicate tag {number} on '{field.FullName}'.");
                }

                string name = field.Name;
                ValidateIdentifier(name);

                if (!names.Add(name))
                    throw new InvalidDataException($"Duplicate protobuf field '{name}' in '{type.FullName}'.");

                var (fieldType, label) = MapFieldType(field.FieldType, declaration.File);

                target.Fields.Add(new ProtoField(name, number, fieldType, label));
            }

            target.Fields.Sort((left, right) => left.Number.CompareTo(right.Number));
        }

        private int? GetFieldTag(FieldDefinition field)
        {
            return _tagResolver(field);
        }

        private (ProtoType Type, ProtoFieldLabel Label) MapFieldType(TypeReference type, ProtoFile file)
        {
            if (type is ArrayType { Rank: 1 } array)
            {
                if (array.ElementType.FullName == "System.Byte")
                    return (new ProtoScalarType(ProtoScalar.Bytes), ProtoFieldLabel.Optional);

                return (MapValueType(array.ElementType, file), ProtoFieldLabel.Repeated);
            }

            if (type is GenericInstanceType generic)
            {
                switch (generic.ElementType.FullName)
                {
                    case "System.Nullable`1":
                        return (MapValueType(generic.GenericArguments[0], file), ProtoFieldLabel.Optional);

                    case "System.Collections.Generic.List`1":
                    case "System.Collections.Generic.IList`1":
                    case "System.Collections.Generic.ICollection`1":
                    case "System.Collections.Generic.IEnumerable`1":
                    case "System.Collections.Generic.IReadOnlyList`1":
                    case "System.Collections.Generic.IReadOnlyCollection`1":
                        return (MapValueType(generic.GenericArguments[0], file), ProtoFieldLabel.Repeated);

                    case "System.Collections.Generic.Dictionary`2":
                    case "System.Collections.Generic.IDictionary`2":
                    case "System.Collections.Generic.IReadOnlyDictionary`2":
                        var key = MapValueType(generic.GenericArguments[0], file);

                        if (key is not ProtoScalarType scalar || scalar.Kind is ProtoScalar.Bytes or ProtoScalar.Double or ProtoScalar.Float)
                            throw new InvalidDataException($"Unsupported map key '{generic.GenericArguments[0].FullName}'.");

                        var value = MapValueType(generic.GenericArguments[1], file);
                        return (new ProtoMapType(scalar.Kind, value), ProtoFieldLabel.Singular);
                }
            }

            return (MapValueType(type, file), ProtoFieldLabel.Optional);
        }

        private ProtoType MapValueType(TypeReference type, ProtoFile file)
        {
            ProtoScalar? kind = type.FullName switch
            {
                "System.Boolean" => ProtoScalar.Bool,
                "System.SByte" or "System.Int16" or "System.Int32" => ProtoScalar.Int32,
                "System.Byte" or "System.UInt16" or "System.UInt32" => ProtoScalar.UInt32,
                "System.Int64" => ProtoScalar.Int64,
                "System.UInt64" => ProtoScalar.UInt64,
                "System.Single" => ProtoScalar.Float,
                "System.Double" => ProtoScalar.Double,
                "System.String" => ProtoScalar.String,
                "System.Byte[]" => ProtoScalar.Bytes,
                _ => null
            };

            if (kind is { } scalar)
                return new ProtoScalarType(scalar);

            var definition = type.Resolve();

            if (definition == null || (!definition.IsEnum && !IsContract(definition)))
                throw new InvalidDataException($"Unsupported protobuf field type '{type.FullName}'.");

            var declaration = Declare(definition);

            if (declaration.File != file && file.Imports.All(import => import.Path != declaration.File.Name))
                file.Imports.Add(new ProtoImport(declaration.File.Name));

            return new ProtoNamedType(declaration.FullName);
        }

        private ProtoFile GetFile(string package)
        {
            if (_files.TryGetValue(package, out var existing))
                return existing;

            if (package.Length != 0)
            {
                foreach (string part in package.Split('.'))
                    ValidateIdentifier(part);
            }

            string name = package.Length == 0 ? "_global.proto" : package + ".proto";

            if (_files.Values.Any(file => file.Name == name))
                throw new InvalidDataException($"Duplicate protobuf file '{name}'.");

            var file = new ProtoFile(name, package.Length == 0 ? null : package, ProtoSyntax.Proto2);
            _files.Add(package, file);
            return file;
        }

        private static bool IsContract(TypeDefinition type)
        {
            return type.Interfaces.Any(implementation => implementation.InterfaceType.FullName == ExtensibleInterface);
        }

        private static string GetNamespace(TypeDefinition type)
        {
            while (type.DeclaringType is { } declaringType)
                type = declaringType;

            return type.Namespace;
        }

        private static string FlattenName(TypeDefinition type, string name)
        {
            while (type.DeclaringType is { } declaringType)
            {
                name = declaringType.Name + "_" + name;
                type = declaringType;
            }

            return name;
        }

        private static void ValidateIdentifier(string name)
        {
            if (string.IsNullOrEmpty(name) || !IsIdentifierStart(name[0]) || name.Skip(1).Any(c => !IsIdentifierStart(c) && c is not (>= '0' and <= '9')))
                throw new InvalidDataException($"Invalid protobuf identifier '{name}'.");
        }

        private static bool IsIdentifierStart(char c)
        {
            return c == '_' || c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
        }
    }
}
