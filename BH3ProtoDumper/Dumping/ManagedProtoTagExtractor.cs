using BH3ProtoDumper.AppModel;
using Iced.Intel;
using Mono.Cecil;
using System.Reflection.PortableExecutable;

namespace BH3ProtoDumper.Dumping;

internal class ManagedProtoTagExtractor
{
    private readonly ApplicationModel _app;

    public ManagedProtoTagExtractor(ApplicationModel app)
    {
        _app = app;
    }

    public Dictionary<FieldDefinition, int> Extract()
    {
        Dictionary<FieldDefinition, int> nativeTags = new();
        List<TypeDefinition> types = _app.Managed.Types.Select(t => t.Definition).ToList();
        NativeProtoCalls calls = new(types);
        if (!calls.HasHeaders)
            Console.WriteLine("No protobuf field-header calls with native addresses were found.");

        Dictionary<uint, int> methodSizes = ReadMethodSizes();
        uint[] methodStarts = methodSizes.Keys.Order().ToArray();
        Dictionary<TypeDefinition, HashSet<(uint Offset, int Tag)>> mappings = new();
        Dictionary<TypeDefinition, Dictionary<uint, FieldDefinition>> fields = new();
        int writerCount = 0;

        foreach (TypeDefinition typeDefinition in types.Where(type => type.IsProtobufSerializer()))
        {
            foreach (MethodDefinition method in typeDefinition.Methods)
            {
                if (method.Name != "Write" || method.Parameters.Count != 2 || !method.TryGetRVA(out AddressInfo address))
                    continue;

                TypeDefinition? type;
                try
                {
                    type = method.Parameters[0].ParameterType.Resolve();
                }
                catch (AssemblyResolutionException)
                {
                    // Specifically this one
                    continue;
                }

                if (type == null || type.IsEnum || !type.Interfaces.Any(i => i.InterfaceType.FullName == "ProtoBuf.IExtensible"))
                    continue;

                if (!fields.TryGetValue(type, out Dictionary<uint, FieldDefinition>? offsets))
                {
                    offsets = GetFields(type);
                    fields.Add(type, offsets);
                }

                if (offsets.Count == 0 || address.Offset >= _app.CodeReader.Count)
                    continue;

                int byteCount = GetMethodSize(address.RVA, methodSizes, methodStarts);
                List<Instruction> instructions = _app.Disassembler.Decode(_app.CodeReader, address.Offset, address.RVA, maxByteCount: byteCount)
                    .Instructions.ToList();

                NativeWriterAnalyzer analyzer = new(offsets.Keys, calls.Resolve);
                HashSet<(uint Offset, int Tag)> tags = analyzer.Analyze(instructions, address.RVA, method.IsStatic);

                if (!mappings.TryGetValue(type, out HashSet<(uint Offset, int Tag)>? candidates))
                {
                    candidates = new();
                    mappings.Add(type, candidates);
                }

                candidates.UnionWith(tags);
                writerCount++;

                //if (type.Name == "StageBeginReq")
                //{

                //    Console.WriteLine($"Found Write method for {type.FullName} at RVA 0x{address.RVA:X8}, Offset 0x{address.Offset:X8}, VA 0x{address.VA:X8}");
                //    if (tags.Count == 0)
                //    {
                //        foreach (Instruction instruction in instructions)
                //            Console.WriteLine($"// [0x{instruction.IP:X}]\t{instruction}");
                //    }
                //}
            }
        }

        foreach (var entry in mappings)
        {
            HashSet<(uint Offset, int Tag)> candidates = entry.Value;
            var byOffset = candidates.ToLookup(candidate => candidate.Offset);
            var byTag = candidates.ToLookup(candidate => candidate.Tag);

            foreach (var field in fields[entry.Key])
            {
                var matches = byOffset[field.Key].ToArray();
                if (matches.Length != 1 || byTag[matches[0].Tag].Count() != 1)
                {
                    //if (entry.Key.Name == "StageBeginReq")
                    //    Console.WriteLine($"  {field.Value.Name} [0x{field.Key:X}] = unresolved");

                    continue;
                }

                int tag = matches[0].Tag;
                nativeTags.Add(field.Value, tag);

                //if (entry.Key.Name == "StageBeginReq")
                //    Console.WriteLine($"  {field.Value.Name} [0x{field.Key:X}] = {tag}");
            }

            //if (entry.Key.Name == "StageBeginReq")
            //{
            //    int resolved = fields[entry.Key].Values.Count(nativeTags.ContainsKey);
            //    Console.WriteLine($"Mapped {resolved}/{fields[entry.Key].Count} fields for {entry.Key.FullName}.");
            //}
        }

        Console.WriteLine($"Mapped {nativeTags.Count:N0} field tags from {writerCount:N0} native Write methods.");
        return nativeTags;
    }

    private static Dictionary<uint, FieldDefinition> GetFields(TypeDefinition type)
    {
        List<(uint Offset, FieldDefinition Field)> fields = new();

        foreach (FieldDefinition field in type.Fields)
        {
            if (field.IsStatic || field.IsLiteral || field.FieldType.FullName == "ProtoBuf.IExtension")
                continue;

            if (field.TryGetNativeOffset(out uint offset))
                fields.Add((offset, field));
        }

        return fields.GroupBy(field => field.Offset)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().Field);
    }

    private static int GetMethodSize(uint rva, Dictionary<uint, int> sizes, uint[] starts)
    {
        if (sizes.TryGetValue(rva, out int size))
            return size;

        int next = ~Array.BinarySearch(starts, rva);
        return next >= 0 && next < starts.Length ? (int)Math.Min(0x10000u, starts[next] - rva) : 0x10000;
    }

    private Dictionary<uint, int> ReadMethodSizes()
    {
        Dictionary<uint, int> sizes = new();

        try
        {
            using FileStream stream = File.OpenRead(_app.UserAssemblyPath);
            using PEReader reader = new(stream);
            if (reader.PEHeaders.CoffHeader.Machine != Machine.Amd64 || reader.PEHeaders.PEHeader is not { } header)
                return sizes;

            var directory = header.ExceptionTableDirectory;
            if (directory.RelativeVirtualAddress == 0 || directory.Size < 12)
                return sizes;

            var section = reader.GetSectionData(directory.RelativeVirtualAddress);
            var data = section.GetReader(0, Math.Min(section.Length, directory.Size));

            while (data.RemainingBytes >= 12)
            {
                uint begin = data.ReadUInt32();
                uint end = data.ReadUInt32();
                data.ReadUInt32();

                if (begin != 0 && end > begin && end - begin <= int.MaxValue)
                    sizes.TryAdd(begin, (int)(end - begin));
            }
        }
        catch (BadImageFormatException)
        {
            sizes.Clear();
        }

        return sizes;
    }
}
