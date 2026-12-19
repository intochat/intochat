using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace DigitalBrain.Runtime.Synapses;

internal sealed class AttributeTypeProvider(MetadataReader metadata, Assembly[] loaded) : ICustomAttributeTypeProvider<string>
{
    public const string SystemType = "System.Type";

    private readonly Dictionary<string, PrimitiveTypeCode> enums = new(StringComparer.Ordinal);

    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();

    public string GetSystemType() => SystemType;

    public bool IsSystemType(string type) => type == SystemType;

    public string GetTypeFromSerializedName(string name) => name;

    public string GetSZArrayType(string elementType) => elementType + "[]";

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var name = MetadataSignatureNames.DefinitionName(metadata, handle);
        var typeNames = new MetadataSignatureNames(metadata);
        foreach (var fieldHandle in metadata.GetTypeDefinition(handle).GetFields())
        {
            var field = metadata.GetFieldDefinition(fieldHandle);
            if ((field.Attributes & FieldAttributes.Static) == 0
                && Enum.TryParse<PrimitiveTypeCode>(field.DecodeSignature(typeNames, null).Replace("System.", "", StringComparison.Ordinal), out var code))
            {
                enums[name] = code;
            }
        }

        return name;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Dynamic synapse PE verification runs in JIT Sandbox or over loaded capability assemblies.")]
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var name = MetadataSignatureNames.TypeName(metadata, handle).Type;
        if (!enums.ContainsKey(name))
        {
            var resolved = loaded
                .Select(a => a.GetType(name.Replace("+", ".", StringComparison.Ordinal), throwOnError: false) ?? NestedType(a, name))
                .FirstOrDefault(t => t is { IsEnum: true });
            if (resolved is not null)
            {
                enums[name] = MapUnderlyingType(Enum.GetUnderlyingType(resolved));
            }
        }

        return name;
    }

    public PrimitiveTypeCode GetUnderlyingEnumType(string type) => enums.TryGetValue(type, out var code) ? code : PrimitiveTypeCode.Int32;

    private static PrimitiveTypeCode MapUnderlyingType(Type underlying) => Type.GetTypeCode(underlying) switch
    {
        TypeCode.SByte => PrimitiveTypeCode.SByte,
        TypeCode.Byte => PrimitiveTypeCode.Byte,
        TypeCode.Int16 => PrimitiveTypeCode.Int16,
        TypeCode.UInt16 => PrimitiveTypeCode.UInt16,
        TypeCode.UInt32 => PrimitiveTypeCode.UInt32,
        TypeCode.Int64 => PrimitiveTypeCode.Int64,
        TypeCode.UInt64 => PrimitiveTypeCode.UInt64,
        _ => PrimitiveTypeCode.Int32,
    };

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Dynamic synapse PE verification runs in JIT Sandbox or over loaded capability assemblies.")]
    private static Type? NestedType(Assembly assembly, string name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 ? null : assembly.GetType(name[..dot] + "+" + name[(dot + 1)..], throwOnError: false);
    }
}
