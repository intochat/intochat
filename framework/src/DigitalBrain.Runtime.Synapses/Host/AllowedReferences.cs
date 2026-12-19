using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace DigitalBrain.Runtime.Synapses;

internal static class AllowedReferences
{
    public static string? FirstDisallowed(byte[] assembly) => Disallowed(assembly).FirstOrDefault();

    public static IEnumerable<string> Disallowed(byte[] assembly)
    {
        using var pe = new PEReader(ImmutableArray.Create(assembly));
        var metadata = pe.GetMetadataReader();
        var loaded = AppDomain.CurrentDomain.GetAssemblies();
        var capabilityCache = new Dictionary<TypeReferenceHandle, bool>();

        var items = NativeAndLayoutViolations(metadata)
            .Concat(TypeReferenceViolations(metadata, loaded, capabilityCache))
            .Concat(MemberReferenceViolations(metadata, loaded, capabilityCache))
            .Concat(MetadataBoundaryScanner.CompilerOnlyCallsOutsideHelpers(pe, metadata))
            .Concat(AttributeTypeArguments(metadata, loaded));

        foreach (var item in items)
        {
            yield return item;
        }
    }

    private static IEnumerable<string> NativeAndLayoutViolations(MetadataReader metadata)
    {
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            if (!method.GetImport().Name.IsNil || (method.Attributes & MethodAttributes.PinvokeImpl) != 0)
            {
                var owner = metadata.GetTypeDefinition(method.GetDeclaringType());
                yield return $"native import {metadata.GetString(owner.Name)}.{metadata.GetString(method.Name)}";
            }
        }

        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if ((type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout
                && !MetadataBoundaryScanner.IsSizedBlob(metadata, type))
            {
                yield return $"explicit layout {metadata.GetString(type.Name)}";
            }
        }

        if (metadata.GetTableRowCount(TableIndex.FieldLayout) > 0)
        {
            yield return "explicit field offsets";
        }
    }

    private static IEnumerable<string> TypeReferenceViolations(
        MetadataReader metadata,
        Assembly[] loaded,
        Dictionary<TypeReferenceHandle, bool> cache)
    {
        foreach (var handle in metadata.TypeReferences)
        {
            var (ns, type) = MetadataSignatureNames.TypeName(metadata, handle);
            if (!AllowedApis.IsAllowedType(ns, type) && !IsCapabilityCached(loaded, metadata, handle, cache))
            {
                yield return type;
            }
        }
    }

    private static IEnumerable<string> MemberReferenceViolations(
        MetadataReader metadata,
        Assembly[] loaded,
        Dictionary<TypeReferenceHandle, bool> cache)
    {
        foreach (var handle in metadata.MemberReferences)
        {
            var reference = metadata.GetMemberReference(handle);
            if (MetadataBoundaryScanner.Parent(metadata, reference.Parent) is not { } parent)
            {
                continue;
            }

            var member = metadata.GetString(reference.Name);
            var parameters = Parameters(metadata, reference);
            if (!AllowedApis.IsAllowedMember(parent.Namespace, parent.Type, member, string.Join(",", parameters))
                && !IsCapabilityCached(loaded, metadata, parent.Handle, cache))
            {
                yield return parent.Type + "." + member;
            }
            else if (parent.Namespace.StartsWith("System.Text.Json", StringComparison.Ordinal)
                && parameters.Contains("System.Type", StringComparer.Ordinal))
            {
                yield return $"{parent.Type}.{member}({string.Join(",", parameters)})";
            }
        }
    }

    private static bool IsCapabilityCached(
        Assembly[] loaded,
        MetadataReader metadata,
        TypeReferenceHandle handle,
        Dictionary<TypeReferenceHandle, bool> cache)
    {
        if (!cache.TryGetValue(handle, out var capability))
        {
            cache[handle] = capability = MetadataBoundaryScanner.IsCapabilityIn(loaded, metadata, handle);
        }

        return capability;
    }

    private static ImmutableArray<string> Parameters(MetadataReader metadata, MemberReference reference)
    {
        if (reference.GetKind() != MemberReferenceKind.Method)
        {
            return [];
        }

        try
        {
            return reference.DecodeMethodSignature(new MetadataSignatureNames(metadata), null).ParameterTypes;
        }
        catch (BadImageFormatException)
        {
            return ["<undecodable>"];
        }
    }

    private static List<string> AttributeTypeArguments(MetadataReader metadata, Assembly[] loaded)
    {
        var own = CollectOwnTypes(metadata);
        var assemblyName = metadata.IsAssembly ? metadata.GetString(metadata.GetAssemblyDefinition().Name) : "";
        var decoder = new AttributeTypeProvider(metadata, loaded);
        var refused = new List<string>();
        foreach (var handle in metadata.CustomAttributes)
        {
            if (TryDecodeAttribute(metadata.GetCustomAttribute(handle), decoder, out var value))
            {
                CollectRefusedAttributeTypes(value, own, assemblyName, loaded, refused);
            }
            else
            {
                refused.Add("undecodable custom attribute");
            }
        }

        return refused;
    }

    private static HashSet<string> CollectOwnTypes(MetadataReader metadata)
    {
        var own = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in metadata.TypeDefinitions)
        {
            _ = own.Add(MetadataSignatureNames.DefinitionName(metadata, handle));
        }

        return own;
    }

    private static bool TryDecodeAttribute(
        CustomAttribute attribute,
        AttributeTypeProvider decoder,
        out CustomAttributeValue<string> value)
    {
        try
        {
            value = attribute.DecodeValue(decoder);
            return true;
        }
        catch (Exception error) when (error is BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            value = default;
            return false;
        }
    }

    private static void CollectRefusedAttributeTypes(
        CustomAttributeValue<string> value,
        HashSet<string> own,
        string assemblyName,
        Assembly[] loaded,
        List<string> refused)
    {
        var arguments = value.FixedArguments.Concat(value.NamedArguments.Select(a => new CustomAttributeTypedArgument<string>(a.Type, a.Value)));
        foreach (var serialized in arguments.SelectMany(TypeValues))
        {
            foreach (var (name, outer, assembly) in SerializedTypeNames.Parse(serialized))
            {
                var isOwn = (assembly is null || string.Equals(assembly, assemblyName, StringComparison.Ordinal)) && own.Contains(name);
                var dot = outer.LastIndexOf('.');
                if (!isOwn && !AllowedApis.IsAllowedType(dot < 0 ? "" : outer[..dot], name)
                    && (assembly is null || !MetadataBoundaryScanner.IsCapabilityNamed(loaded, assembly, name)))
                {
                    refused.Add($"typeof({name}) in an attribute");
                }
            }
        }
    }

    private static IEnumerable<string> TypeValues(CustomAttributeTypedArgument<string> argument) => argument.Value switch
    {
        ImmutableArray<CustomAttributeTypedArgument<string>> items => items.SelectMany(TypeValues),
        string name when argument.Type == AttributeTypeProvider.SystemType => [name],
        _ => [],
    };
}
