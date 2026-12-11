using Mono.Cecil;

namespace BH3ProtoDumper;

public static class CecilEX
{
    public static AddressInfo GetRVA(this MethodReference method)
    {
        if (IsOpenGenericMethod(method))
            throw new Exception($"Method {method.FullName} is an open generic method.");
        CustomAttribute? customAttribute = method.Resolve().CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "AddressAttribute");
        if (customAttribute == null)
            throw new Exception($"Method {method.FullName} does not have an AddressAttribute.");
        string RVA = customAttribute.Fields.FirstOrDefault(f => f.Name == "RVA").Argument.Value?.ToString() ?? throw new Exception($"Method {method.FullName} has an AddressAttribute with no RVA.");
        string Offset = customAttribute.Fields.FirstOrDefault(f => f.Name == "Offset").Argument.Value?.ToString() ?? throw new Exception($"Method {method.FullName} has an AddressAttribute with no Offset.");
        string VA = customAttribute.Fields.FirstOrDefault(f => f.Name == "VA").Argument.Value?.ToString() ?? throw new Exception($"Method {method.FullName} has an AddressAttribute with no VA.");
        return new AddressInfo(Convert.ToUInt32(RVA, 16), Convert.ToUInt32(Offset, 16), Convert.ToUInt64(VA, 16));
    }

    public static bool TryGetRVA(this MethodDefinition method, out AddressInfo address)
    {
        address = default;

        CustomAttribute? attribute = method.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "AddressAttribute");
        if (attribute == null)
            return false;

        if (!TryReadHex(attribute, "RVA", out ulong rva) || rva == 0 || rva > uint.MaxValue ||
            !TryReadHex(attribute, "Offset", out ulong offset) || offset > uint.MaxValue ||
            !TryReadHex(attribute, "VA", out ulong va) || va == 0)
            return false;

        address = new AddressInfo((uint)rva, (uint)offset, va);
        return true;
    }

    public static bool TryGetNativeOffset(this FieldDefinition field, out uint offset)
    {
        offset = 0;

        CustomAttribute? attribute = field.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "FieldOffsetAttribute");
        if (attribute == null)
            return false;

        if (!TryReadHex(attribute, "Offset", out ulong value) || value > uint.MaxValue)
            return false;

        offset = (uint)value;
        return true;
    }

    private static bool TryReadHex(CustomAttribute attribute, string field, out ulong value)
    {
        string? text = attribute.Fields.FirstOrDefault(f => f.Name == field).Argument.Value?.ToString();
        if (text != null && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            text = text[2..];

        return ulong.TryParse(text, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    public static bool IsProtobufSerializer(this TypeReference typeReference)
    {
        if (typeReference is not TypeDefinition typeDefinition)
            return false;
        return typeDefinition.BaseType != null && typeDefinition.BaseType.FullName == "ProtoBuf.Meta.TypeModel";
    }

    public static uint GetNativeOffset(this FieldReference fieldReference)
    {
        CustomAttribute? customAttribute = fieldReference.Resolve().CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "FieldOffsetAttribute");
        if (customAttribute == null)
            throw new Exception($"Field {fieldReference.FullName} does not have a FieldOffsetAttribute.");
        string offset = customAttribute.Fields.FirstOrDefault(f => f.Name == "Offset").Argument.Value?.ToString() ?? throw new Exception($"Field {fieldReference.FullName} has a FieldOffsetAttribute with no offset.");
        return Convert.ToUInt32(offset, 16);
    }

    public static bool IsOpenGenericMethod(this MethodReference method) => method.HasGenericParameters && !method.IsGenericInstance;
}

public record struct AddressInfo(uint RVA, uint Offset, ulong VA)
{
    public override string ToString() => $"RVA: 0x{RVA:X8}, Offset: 0x{Offset:X8}, VA: 0x{VA:X8}";
}