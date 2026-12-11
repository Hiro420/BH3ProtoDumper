using BH3ProtoDumper.AppModel;
using BH3ProtoDumper.AppModel.Protobuf;
using BH3ProtoDumper.Dumping;
using Mono.Cecil;
using System.Text;

namespace BH3ProtoDumper;

public class Program
{
    public static void Main(string[] args)
    {
        string UAPath = args.FirstOrDefault(arg => Path.GetFileName(arg).Equals("UserAssembly.dll", StringComparison.OrdinalIgnoreCase))
            ?? "UserAssembly.dll";
        string DllsDir = args.FirstOrDefault(arg => !arg.Equals(UAPath, StringComparison.OrdinalIgnoreCase))
            ?? "Dll";

        if (!Directory.Exists(DllsDir))
        {
            Console.WriteLine($"Dlls directory '{DllsDir}' does not exist.");
            return;
        }
        if (!File.Exists(UAPath))
        {
            Console.WriteLine($"UserAssembly.dll '{UAPath}' does not exist.");
            return;
        }

        using var app = ApplicationModel.Load(UAPath, DllsDir);

        Console.WriteLine($"Loaded {app.Managed.Assemblies.Count:N0} assemblies and {app.Managed.Types.Count:N0} types.");
        Console.WriteLine($"Found {app.ProtobufTypes.Count:N0} protobuf types.");

        foreach (string path in app.Managed.SkippedFiles)
            Console.WriteLine($"Skipped '{Path.GetFileName(path)}' (not a managed assembly or invalid metadata).");

        ManagedProtoSchemaReader schemaReader = new ManagedProtoSchemaReader();
        Dictionary<FieldDefinition, int> nativeTags = new ManagedProtoTagExtractor(app).Extract();
        ProtoSchema schema = schemaReader.Read(app.Managed, field => nativeTags.TryGetValue(field, out int tag) ? tag : null);

        string? gameVer = null;
        TypeDefinition? GlobalVars = app.Managed.Types.FirstOrDefault(t => t.Definition.FullName == "MoleMole.GlobalVars")?.Definition;
        if (GlobalVars != null)
        {
            FieldDefinition? versionField = GlobalVars.Fields.FirstOrDefault(f => f.Name == "VERSION");
            gameVer = versionField?.Constant as string;
        }

        foreach (ProtoFile file in schema.Files)
        {

            if (file.Package != "proto")
                continue; // The rest are junk, uncomment if still want them

            string fileName;
            if (file.Name == "proto.proto")
                fileName = gameVer == null ? "BH3.proto" : $"BH3_{gameVer}.proto";
            else
                fileName = file.Name;
            File.WriteAllText(fileName, new ProtoSchemaWriter().Render(file), new UTF8Encoding(false));
            Console.WriteLine($"Wrote '{fileName}' with {file.Declarations.Count:N0} declarations.");
        }
    }
}
