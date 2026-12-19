using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Runtime.Synapses;

internal static class ContractAbi
{
    private const string ContractsSuffix = ".Contracts";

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

    private static bool IsContractAssembly(string assemblyName) =>
        assemblyName.EndsWith(ContractsSuffix, StringComparison.Ordinal);

    private static void AppendSurface(MetadataReader metadata, List<string> lines)
    {
        lines.Add("assembly " + metadata.GetString(metadata.GetAssemblyDefinition().Name));
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if (!IsExported(metadata, type))
            {
                continue;
            }

            var name = MetadataSignatureNames.DefinitionName(metadata, handle);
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

    private static bool IsExported(MetadataReader metadata, TypeDefinition type)
    {
        var visibility = type.Attributes & TypeAttributes.VisibilityMask;
        while (visibility == TypeAttributes.NestedPublic || visibility == TypeAttributes.NestedFamily || visibility == TypeAttributes.NestedFamORAssem)
        {
            var declaring = type.GetDeclaringType();
            if (declaring.IsNil)
            {
                return false;
            }

            type = metadata.GetTypeDefinition(declaring);
            visibility = type.Attributes & TypeAttributes.VisibilityMask;
        }

        return visibility == TypeAttributes.Public
            && !metadata.GetString(type.Namespace).StartsWith("OrleansCodeGen", StringComparison.Ordinal);
    }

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
                    ? MetadataSignatureNames.RawTypeReferenceName(metadata, (TypeReferenceHandle)reference.Parent)
                    : default;
            case HandleKind.MethodDefinition:
                var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)constructor);
                var declaring = metadata.GetTypeDefinition(definition.GetDeclaringType());
                return (metadata.GetString(declaring.Namespace), metadata.GetString(declaring.Name));
            default:
                return default;
        }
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
        => PropertyMembers(metadata, type)
            .Concat(FieldMembers(metadata, type))
            .Concat(MethodMembers(metadata, type))
            .Concat(NestedTypeMembers(metadata, type));

    private static IEnumerable<string> PropertyMembers(MetadataReader metadata, TypeDefinition type)
    {
        foreach (var property in type.GetProperties())
        {
            yield return $"property {metadata.GetString(metadata.GetPropertyDefinition(property).Name)}";
        }
    }

    private static IEnumerable<string> FieldMembers(MetadataReader metadata, TypeDefinition type)
    {
        foreach (var field in type.GetFields())
        {
            var definition = metadata.GetFieldDefinition(field);
            if ((definition.Attributes & FieldAttributes.Public) != 0 && !metadata.GetString(definition.Name).StartsWith('<'))
            {
                yield return $"field {metadata.GetString(definition.Name)}";
            }
        }
    }

    private static IEnumerable<string> MethodMembers(MetadataReader metadata, TypeDefinition type)
    {
        var typeNames = new MetadataSignatureNames(metadata, includeTypeArguments: true);
        foreach (var method in type.GetMethods())
        {
            var definition = metadata.GetMethodDefinition(method);
            if ((definition.Attributes & MethodAttributes.Public) == 0
                || ((definition.Attributes & MethodAttributes.Static) != 0 && metadata.GetString(definition.Name) == ".cctor"))
            {
                continue;
            }

            var parameters = definition.DecodeSignature(typeNames, null);
            yield return $"method {metadata.GetString(definition.Name)}({string.Join(",", parameters)})";
        }
    }

    private static IEnumerable<string> NestedTypeMembers(MetadataReader metadata, TypeDefinition type)
    {
        foreach (var nested in type.GetNestedTypes())
        {
            var definition = metadata.GetTypeDefinition(nested);
            if ((definition.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.NestedPublic)
            {
                yield return $"nested {metadata.GetString(definition.Name)}";
            }
        }
    }
}
