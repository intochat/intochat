using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Runtime.Synapses;

/// <summary>
/// Fingerprints the exported API surface of the referenced contract assemblies from their PE metadata, without loading
/// them: simple name, exported types, members and alias attributes (signal, state, neuron). A build compiled against
/// another fingerprint is stale and must be rebuilt from its stored source.
/// </summary>
internal static class ContractAbi
{
    private const string ContractPrefix = "IntoChat.";
    private const string ContractsSuffix = ".Contracts";

    /// <summary>The SHA-256 hex fingerprint of the contract assemblies among <paramref name="paths"/>, or an empty hash when there are none.</summary>
    public static string Fingerprint(IReadOnlyList<string> paths)
    {
        var lines = new List<string>();
        foreach (var path in paths)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                continue;
            }

            var metadata = pe.GetMetadataReader();
            if (!metadata.IsAssembly || !IsContractAssembly(metadata.GetString(metadata.GetAssemblyDefinition().Name)))
            {
                continue;
            }

            AppendSurface(metadata, lines);
        }

        lines.Sort(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    // An assembly compiled against by synapses that keeps a frozen public ABI: an OS contract assembly.
    private static bool IsContractAssembly(string assemblyName) =>
        assemblyName.StartsWith(ContractPrefix, StringComparison.Ordinal)
        && (assemblyName.EndsWith(ContractsSuffix, StringComparison.Ordinal)
            || string.Equals(assemblyName, "IntoChat.OS.Contracts", StringComparison.Ordinal));

    private static void AppendSurface(MetadataReader metadata, List<string> lines)
    {
        var assemblyName = metadata.GetString(metadata.GetAssemblyDefinition().Name);
        lines.Add("assembly " + assemblyName);
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if (!IsExported(metadata, handle, type))
            {
                continue;
            }

            var name = FullName(metadata, handle);
            var kind = (type.Attributes & TypeAttributes.Interface) != 0 ? "interface" : "type";
            lines.Add($"type {kind} {name}");

            foreach (var alias in AliasAttributes(metadata, type.GetCustomAttributes()))
            {
                lines.Add($"alias {name} {alias}");
            }

            foreach (var member in Members(metadata, type))
            {
                lines.Add($"member {name} {member}");
            }
        }
    }

    private static bool IsExported(MetadataReader metadata, TypeDefinitionHandle handle, TypeDefinition type)
    {
        var visibility = type.Attributes & TypeAttributes.VisibilityMask;
        while (visibility == TypeAttributes.NestedPublic || visibility == TypeAttributes.NestedFamily || visibility == TypeAttributes.NestedFamORAssem)
        {
            var declaring = type.GetDeclaringType();
            if (declaring.IsNil)
            {
                return false;
            }

            handle = declaring;
            type = metadata.GetTypeDefinition(handle);
            visibility = type.Attributes & TypeAttributes.VisibilityMask;
        }

        return visibility == TypeAttributes.Public
            && !metadata.GetString(type.Namespace).StartsWith("OrleansCodeGen", StringComparison.Ordinal);
    }

    private static string FullName(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        var name = metadata.GetString(type.Name);
        if (!type.GetDeclaringType().IsNil)
        {
            return FullName(metadata, type.GetDeclaringType()) + "." + name;
        }

        var ns = metadata.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    // [Signal("alias")], [State("alias")], [NeuronAlias("alias")], [DefaultNeuronType("type")], [Signal] on a type.
    private static IEnumerable<string> AliasAttributes(MetadataReader metadata, CustomAttributeHandleCollection attributes)
    {
        foreach (var handle in attributes)
        {
            var attribute = metadata.GetCustomAttribute(handle);
            var (ns, name) = AttributeName(metadata, attribute.Constructor);
            if (ns != "DigitalBrain" && ns != "DigitalBrain.Contracts")
            {
                continue;
            }

            switch (name)
            {
                case "SignalAttribute":
                case "StateAttribute":
                case "NeuronAliasAttribute":
                case "DefaultNeuronTypeAttribute":
                    yield return $"{name} {StringArgument(metadata, attribute)}";
                    break;
                case "EphemeralSignalAttribute":
                    yield return name;
                    break;
            }
        }
    }

    private static (string Namespace, string Name) AttributeName(MetadataReader metadata, EntityHandle constructor)
    {
        switch (constructor.Kind)
        {
            case HandleKind.MemberReference:
                var reference = metadata.GetMemberReference((MemberReferenceHandle)constructor);
                return reference.Parent.Kind == HandleKind.TypeReference
                    ? TypeReferenceName(metadata, (TypeReferenceHandle)reference.Parent)
                    : default;
            case HandleKind.MethodDefinition:
                var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)constructor);
                var declaring = metadata.GetTypeDefinition(definition.GetDeclaringType());
                return (metadata.GetString(declaring.Namespace), metadata.GetString(declaring.Name));
            default:
                return default;
        }
    }

    private static (string Namespace, string Name) TypeReferenceName(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var reference = metadata.GetTypeReference(handle);
        return (metadata.GetString(reference.Namespace), metadata.GetString(reference.Name));
    }

    private static string StringArgument(MetadataReader metadata, CustomAttribute attribute)
    {
        try
        {
            var blob = metadata.GetBlobReader(attribute.Value);
            if (blob.Length < 4 || blob.ReadUInt16() != 0x0001)
            {
                return attribute.Value.IsNil ? "" : "<undecodable>";
            }

            return blob.ReadSerializedString() ?? "";
        }
        catch (BadImageFormatException)
        {
            return "<undecodable>";
        }
    }

    private static IEnumerable<string> Members(MetadataReader metadata, TypeDefinition type)
    {
        foreach (var property in type.GetProperties())
        {
            var definition = metadata.GetPropertyDefinition(property);
            yield return $"property {metadata.GetString(definition.Name)}";
        }

        foreach (var field in type.GetFields())
        {
            var definition = metadata.GetFieldDefinition(field);
            if ((definition.Attributes & FieldAttributes.Public) != 0 && !metadata.GetString(definition.Name).StartsWith('<'))
            {
                yield return $"field {metadata.GetString(definition.Name)}";
            }
        }

        foreach (var method in type.GetMethods())
        {
            var definition = metadata.GetMethodDefinition(method);
            if ((definition.Attributes & MethodAttributes.Public) == 0
                || ((definition.Attributes & MethodAttributes.Static) != 0 && metadata.GetString(definition.Name) == ".cctor"))
            {
                continue;
            }

            var parameters = definition.DecodeSignature(new ParameterNames(metadata), null);
            yield return $"method {metadata.GetString(definition.Name)}({string.Join(",", parameters)})";
        }

        foreach (var nested in type.GetNestedTypes())
        {
            var definition = metadata.GetTypeDefinition(nested);
            if ((definition.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.NestedPublic)
            {
                yield return $"nested {metadata.GetString(definition.Name)}";
            }
        }
    }

    // Parameter and return type names as the widget names them: full names, generic arity kept, nested joined by '.'.
    private sealed class ParameterNames(MetadataReader metadata) : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode switch
        {
            PrimitiveTypeCode.Int32 => "Int32",
            PrimitiveTypeCode.Int16 => "Int16",
            PrimitiveTypeCode.Int64 => "Int64",
            PrimitiveTypeCode.UInt16 => "UInt16",
            PrimitiveTypeCode.UInt32 => "UInt32",
            PrimitiveTypeCode.UInt64 => "UInt64",
            PrimitiveTypeCode.Single => "Single",
            PrimitiveTypeCode.Double => "Double",
            PrimitiveTypeCode.Boolean => "Boolean",
            PrimitiveTypeCode.Char => "Char",
            PrimitiveTypeCode.SByte => "SByte",
            PrimitiveTypeCode.Byte => "Byte",
            PrimitiveTypeCode.String => "String",
            PrimitiveTypeCode.Object => "Object",
            PrimitiveTypeCode.IntPtr => "IntPtr",
            PrimitiveTypeCode.UIntPtr => "UIntPtr",
            PrimitiveTypeCode.Void => "Void",
            _ => typeCode.ToString(),
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => FullName(metadata, handle);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var (ns, name) = TypeReferenceName(metadata, handle);
            return ns.Length == 0 ? name : ns + "." + name;
        }

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            metadata.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPinnedType(string elementType) => elementType;
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
            genericType + "<" + string.Join(",", typeArguments) + ">";
        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "method*";
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
    }
}
