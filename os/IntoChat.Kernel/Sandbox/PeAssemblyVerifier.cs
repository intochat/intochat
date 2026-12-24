using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace IntoChat.Sandbox;

public static class PeAssemblyVerifier
{
    public const int MaxAssemblyBytes = 1024 * 1024;

    private static readonly FrozenSet<string> AdmittedAssemblies = FrozenSet.ToFrozenSet(
    [
        "IntoChat",
        "IntoChat.Sdk.Wire",
        "IntoChat.UI",
        "DigitalBrain",
        "Microsoft.Extensions.Logging.Abstractions",
        "netstandard",
        "mscorlib",
        "System",
        "System.Private.CoreLib",
        "System.Runtime",
        "System.Collections",
        "System.Collections.Concurrent",
        "System.Collections.Immutable",
        "System.Linq",
        "System.Memory",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Threading",
        "System.Threading.Tasks",
    ], StringComparer.OrdinalIgnoreCase);

    public static bool IsAssemblyAllowed(string? assemblyName)
        => !string.IsNullOrWhiteSpace(assemblyName) && AdmittedAssemblies.Contains(assemblyName);

    public static string[] VerifyAdmittedSurfaceAndNoPInvoke(ReadOnlySpan<byte> peBytes)
    {
        if (peBytes.IsEmpty)
        {
            return ["Compiled assembly image is empty."];
        }

        if (peBytes.Length > MaxAssemblyBytes)
        {
            return [$"Compiled assembly is {peBytes.Length} bytes, exceeding the {MaxAssemblyBytes}-byte (1 MiB) cap."];
        }

        var errors = new List<string>();
        try
        {
            using var stream = new MemoryStream(peBytes.ToArray(), writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return ["Compiled PE image does not contain CLI metadata."];
            }

            VerifyMetadata(pe.GetMetadataReader(), errors);
        }
        catch (BadImageFormatException ex)
        {
            errors.Add($"Malformed PE assembly metadata: {ex.Message}");
        }

        return [.. errors];
    }

    private static void VerifyMetadata(MetadataReader reader, List<string> errors)
    {
        if (!reader.IsAssembly)
        {
            errors.Add("Compiled CLI metadata image is not a valid managed assembly.");
        }

        foreach (var handle in reader.AssemblyReferences)
        {
            var refName = reader.GetString(reader.GetAssemblyReference(handle).Name);
            if (!IsAssemblyAllowed(refName))
            {
                errors.Add($"Referenced assembly '{refName}' is not permitted by PeAssemblyVerifier.");
            }
        }

        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
            }
        }

        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if ((type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout
                && !IsCompilerPrivateSizedBlob(reader, type))
            {
                errors.Add($"Explicit struct layout '{reader.GetString(type.Name)}' is restricted in behavior scripts.");
            }
        }
    }

    private static bool IsCompilerPrivateSizedBlob(MetadataReader metadata, TypeDefinition type)
    {
        if (type.GetDeclaringType().IsNil || type.GetFields().Count > 0)
        {
            return false;
        }

        var owner = metadata.GetTypeDefinition(type.GetDeclaringType());
        return owner.GetDeclaringType().IsNil
            && owner.Namespace.IsNil
            && string.Equals(metadata.GetString(owner.Name), "<PrivateImplementationDetails>", StringComparison.Ordinal);
    }
}
