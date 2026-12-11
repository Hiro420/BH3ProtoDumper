using Mono.Cecil;

namespace BH3ProtoDumper.Dumping;

internal enum NativeProtoCallKind
{
    Header,
    Value,
    TaggedValue,
    FieldAccessor,
    StartSubItem,
    EndSubItem
}

internal readonly record struct NativeProtoCall(NativeProtoCallKind Kind, int ValueArgument = -1, int TagArgument = -1, bool IsFloatingPoint = false);

internal sealed class NativeProtoCalls
{
    private readonly Dictionary<ulong, NativeProtoCall?> _calls = new();

    public NativeProtoCalls(IEnumerable<TypeDefinition> types)
    {
        foreach (TypeDefinition type in types)
        {
            bool isSerializer = type.IsProtobufSerializer();
            bool isWriter = type.FullName == "ProtoBuf.ProtoWriter";
            bool isProtobuf = isWriter || isSerializer || type.FullName.StartsWith("ProtoBuf.", StringComparison.Ordinal);
            bool isAccessor = type.FullName.StartsWith("System.Collections.", StringComparison.Ordinal) || type.FullName.StartsWith("System.Nullable`", StringComparison.Ordinal);

            if (!isProtobuf && !isAccessor)
                continue;

            foreach (MethodDefinition method in type.Methods)
            {
                NativeProtoCall? call = Describe(method, isWriter, isProtobuf, isAccessor);

                if (!call.HasValue || !method.TryGetRVA(out AddressInfo address))
                    continue;

                if (_calls.TryGetValue(address.RVA, out NativeProtoCall? existing) && existing != call)
                    _calls[address.RVA] = null;
                else
                    _calls.TryAdd(address.RVA, call);
            }
        }
    }

    public bool HasHeaders => _calls.Values.Any(call => call?.Kind is NativeProtoCallKind.Header or NativeProtoCallKind.TaggedValue);

    public NativeProtoCall? Resolve(ulong address) => _calls.TryGetValue(address, out NativeProtoCall? call) ? call : null;

    private static NativeProtoCall? Describe(MethodDefinition method, bool isWriter, bool isProtobuf, bool isAccessor)
    {
        if (isAccessor && method.HasThis && method.Name is "get_Item" or "get_Current" or "get_Value" or "GetValueOrDefault" or "GetEnumerator")
            return new NativeProtoCall(NativeProtoCallKind.FieldAccessor, 0, IsFloatingPoint: method.ReturnType.FullName is "System.Single" or "System.Double");

        if (!isProtobuf)
            return null;

        int firstArgument = method.HasThis ? 1 : 0;
        int writer = -1;
        int tag = -1;
        int value = -1;
        bool isFloatingPoint = false;

        foreach (ParameterDefinition parameter in method.Parameters)
        {
            int argument = firstArgument + parameter.Index;
            string type = parameter.ParameterType.FullName;

            if (type == "ProtoBuf.ProtoWriter")
                writer = argument;
            else if (type == "System.Int32" && parameter.Name is "fieldNumber" or "fieldTag" or "tag")
                tag = argument;
            else if (type == "ProtoBuf.WireType")
                continue;
            else if (value == -1)
            {
                value = argument;
                isFloatingPoint = type is "System.Single" or "System.Double";
            }
        }

        if (isWriter && method.Name == "WriteFieldHeader")
        {
            if (tag == -1 && method.Parameters.Count > 0 && method.Parameters[0].ParameterType.FullName == "System.Int32")
                tag = firstArgument;

            return tag >= 0 ? new NativeProtoCall(NativeProtoCallKind.Header, TagArgument: tag) : null;
        }

        if (isWriter && method.Name == "EndSubItem")
            return new NativeProtoCall(NativeProtoCallKind.EndSubItem);

        if ((writer == -1 && !(isWriter && method.HasThis)) || value == -1)
            return null;

        if (isWriter && method.Name == "StartSubItem")
            return new NativeProtoCall(NativeProtoCallKind.StartSubItem, value, tag, isFloatingPoint);

        if (method.Name.StartsWith("Write", StringComparison.Ordinal))
            return new NativeProtoCall(tag == -1 ? NativeProtoCallKind.Value : NativeProtoCallKind.TaggedValue, value, tag, isFloatingPoint);

        return null;
    }
}
