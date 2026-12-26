using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox;

public static class PeAssemblyVerifier
{
    public const int MaxAssemblyBytes = 1024 * 1024;

    private static readonly FrozenSet<string> AdmittedAssemblies = FrozenSet.ToFrozenSet(
    [
        "IntoChat",
        "IntoChat.Sdk.Orleans",
        "IntoChat.Sdk.Secrets",
        "IntoChat.Sdk.Connectors",
        "IntoChat.Sdk.Settings",
        "IntoChat.Sdk.Identity",
        "IntoChat.Sdk.Cloud",
        "IntoChat.Sdk.UI",
        "IntoChat.Sdk.AI",
        "IntoChat.Sdk.Storage",
        "IntoChat.Sdk.Data",
        "IntoChat.Sdk.Memory",
        "IntoChat.Sdk.Tools",
        "IntoChat.Sdk.Sandbox",
        "DigitalBrain",
        "Orleans.Core.Abstractions",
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

    private static readonly FrozenSet<string> ForbiddenCoreTypes = FrozenSet.ToFrozenSet(
    [
        "System.AppDomain",
        "System.Reflection.Assembly",
        "System.Runtime.CompilerServices.Unsafe",
        "System.Runtime.InteropServices.Marshal",
        "System.Runtime.InteropServices.GCHandle",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Runtime.Loader.AssemblyLoadContext",
        "System.Diagnostics.Process",
        "System.Net.Http.HttpClient",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> ForbiddenMemberNames = FrozenSet.ToFrozenSet(
    [
        "Load",
        "LoadFrom",
        "LoadFile",
        "UnsafeLoadFrom",
        "GetProcAddress",
    ], StringComparer.Ordinal);

    public static bool IsAssemblyAllowed(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        if (AdmittedAssemblies.Contains(assemblyName))
        {
            return true;
        }

        if (IsRestrictedContractName(assemblyName))
        {
            return false;
        }

        return IsTrustedAdmittedContractAssembly(assemblyName, AppContext.BaseDirectory);
    }

    public static bool IsRestrictedContractName(string assemblyName)
        => assemblyName.Contains(".Identity.", StringComparison.OrdinalIgnoreCase)
            || assemblyName.Contains(".Auth.", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.Identity.Contracts", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Verifies that a contract assembly exists in the trusted Kernel-shipped directory,
    /// carries <c>[AssemblyMetadata("IntoChat.ContractsHost", "true")]</c>, and does NOT carry
    /// <see cref="IntoChatOSRestrictedContractAttribute"/>.
    /// </summary>
    public static bool IsTrustedAdmittedContractAssembly(string assemblyName, string trustedDirectory, string? expectedSha256 = null)
    {
        if (string.IsNullOrWhiteSpace(assemblyName) || IsRestrictedContractName(assemblyName))
        {
            return false;
        }

        // Prevent path traversal in assembly names
        if (assemblyName.IndexOfAny(['/', '\\', ':', '*']) >= 0 || assemblyName.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var candidatePath = Path.Combine(trustedDirectory, assemblyName + ".dll");
        if (!File.Exists(candidatePath))
        {
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(candidatePath);
            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actualSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return false;
            }

            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                return false;
            }

            var hasContractsHostMetadata = false;
            foreach (var attrHandle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                var attrTypeName = GetAttributeTypeFullName(reader, attr);
                if (string.Equals(attrTypeName, typeof(IntoChatOSRestrictedContractAttribute).FullName, StringComparison.Ordinal))
                {
                    return false;
                }

                if (string.Equals(attrTypeName, typeof(AssemblyMetadataAttribute).FullName, StringComparison.Ordinal))
                {
                    var blob = reader.GetBlobReader(attr.Value);
                    if (blob.Length >= 4 && blob.ReadUInt16() == 0x0001)
                    {
                        var key = blob.ReadSerializedString();
                        var value = blob.ReadSerializedString();
                        if (string.Equals(key, "IntoChat.ContractsHost", StringComparison.Ordinal)
                            && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                        {
                            hasContractsHostMetadata = true;
                        }
                    }
                }
            }

            return hasContractsHostMetadata;
        }
        catch
        {
            return false;
        }
    }

    public static string CanonicalPublisherPrefix(string publisherId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisherId);
        var trimmed = publisherId.Trim();
        if (string.Equals(trimmed, "intochat", StringComparison.OrdinalIgnoreCase))
        {
            return "IntoChat";
        }

        if (string.Equals(trimmed, "1password", StringComparison.OrdinalIgnoreCase))
        {
            return "OnePassword";
        }

        var parts = trimmed.Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder();
        foreach (var part in parts)
        {
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1)
            {
                sb.Append(part[1..]);
            }
        }

        return sb.Length > 0 && char.IsDigit(sb[0]) ? "_" + sb : sb.ToString();
    }

    public static string[] VerifyPublisherNamespaceIsolation(ReadOnlySpan<byte> peBytes, string publisherId)
    {
        if (peBytes.IsEmpty)
        {
            return ["Compiled assembly image is empty."];
        }

        if (string.IsNullOrWhiteSpace(publisherId))
        {
            return ["Publisher identifier is required for namespace isolation verification."];
        }

        var expectedPrefix = CanonicalPublisherPrefix(publisherId);
        var expectedSoftwareRoot = expectedPrefix + ".Software";
        var isFirstParty = string.Equals(publisherId.Trim(), "intochat", StringComparison.OrdinalIgnoreCase);
        var errors = new List<string>();

        try
        {
            using var stream = new MemoryStream(peBytes.ToArray(), writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return ["Compiled PE image does not contain CLI metadata."];
            }

            var reader = pe.GetMetadataReader();
            foreach (var handle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(handle);
                var typeName = reader.GetString(type.Name);
                var ns = reader.GetString(type.Namespace);
                if (string.IsNullOrEmpty(ns)
                    || string.Equals(typeName, "<Module>", StringComparison.Ordinal)
                    || typeName.StartsWith("<", StringComparison.Ordinal)
                    || ns.StartsWith("OrleansCodeGen", StringComparison.Ordinal)
                    || ns.StartsWith("IntoChat.Generated", StringComparison.Ordinal)
                    || ns.StartsWith("System.Text.RegularExpressions.Generated", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.AspNetCore.Http.Generated", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.Extensions.Configuration.Binder.SourceGeneration", StringComparison.Ordinal)
                    || ns.StartsWith("Xunit.AutoGenerated", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!isFirstParty
                    && (string.Equals(ns, "IntoChat", StringComparison.OrdinalIgnoreCase)
                        || ns.StartsWith("IntoChat.", StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add($"Publisher '{publisherId}' is forbidden from declaring types in reserved namespace '{ns}' ({typeName}).");
                    continue;
                }

                if (!string.Equals(ns, expectedSoftwareRoot, StringComparison.Ordinal)
                    && !ns.StartsWith(expectedSoftwareRoot + ".", StringComparison.Ordinal))
                {
                    errors.Add($"Publisher '{publisherId}' must declare types under '{expectedSoftwareRoot}.*', found '{ns}.{typeName}'.");
                }
            }
        }
        catch (BadImageFormatException ex)
        {
            errors.Add($"Malformed PE assembly metadata: {ex.Message}");
        }

        return [.. errors];
    }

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
            var asmRef = reader.GetAssemblyReference(handle);
            var refName = reader.GetString(asmRef.Name);
            if (!IsAssemblyAllowed(refName))
            {
                errors.Add($"Referenced assembly '{refName}' is not permitted by PeAssemblyVerifier.");
            }
        }

        foreach (var handle in reader.TypeReferences)
        {
            var typeRef = reader.GetTypeReference(handle);
            var fullName = FormatTypeName(reader.GetString(typeRef.Namespace), reader.GetString(typeRef.Name));
            if (ForbiddenCoreTypes.Contains(fullName))
            {
                errors.Add($"Referenced type '{fullName}' is forbidden in behavior scripts.");
            }
        }

        foreach (var handle in reader.MemberReferences)
        {
            var memberRef = reader.GetMemberReference(handle);
            var memberName = reader.GetString(memberRef.Name);
            if (memberRef.Parent.Kind == HandleKind.TypeReference)
            {
                var parent = reader.GetTypeReference((TypeReferenceHandle)memberRef.Parent);
                var parentFullName = FormatTypeName(reader.GetString(parent.Namespace), reader.GetString(parent.Name));
                if (ForbiddenCoreTypes.Contains(parentFullName)
                    || (string.Equals(parentFullName, "System.Reflection.Assembly", StringComparison.Ordinal)
                        && ForbiddenMemberNames.Contains(memberName)))
                {
                    errors.Add($"Referenced member '{parentFullName}.{memberName}' is forbidden in behavior scripts.");
                }
            }
        }

        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
            }

            if ((method.ImplAttributes & MethodImplAttributes.InternalCall) != 0)
            {
                errors.Add($"InternalCall method '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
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

    private static string FormatTypeName(string ns, string name)
        => string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";

    private static string? GetAttributeTypeFullName(MetadataReader reader, CustomAttribute attr)
    {
        if (attr.Constructor.Kind == HandleKind.MemberReference)
        {
            var memberRef = reader.GetMemberReference((MemberReferenceHandle)attr.Constructor);
            if (memberRef.Parent.Kind == HandleKind.TypeReference)
            {
                var typeRef = reader.GetTypeReference((TypeReferenceHandle)memberRef.Parent);
                return FormatTypeName(reader.GetString(typeRef.Namespace), reader.GetString(typeRef.Name));
            }
        }

        return null;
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
