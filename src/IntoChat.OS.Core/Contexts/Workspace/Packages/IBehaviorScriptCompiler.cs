using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Result of compiling and validating a C# behavior script into an in-memory PE assembly.</summary>
public sealed record BehaviorScriptCompilation(
    bool Succeeded,
    byte[] AssemblyBytes,
    byte[] SymbolsBytes,
    BehaviorCapabilities Capabilities,
    string[] Errors)
{
    public static string ComputeSha256(string csharpSource)
    {
        ArgumentNullException.ThrowIfNull(csharpSource);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csharpSource)));
    }
}

/// <summary>Result of validating and compiling an <see cref="AppPackage"/> into a sandbox-ready PE assembly.</summary>
public sealed record CompiledAppPackage(
    bool Succeeded,
    byte[] AssemblyBytes,
    AppPackage? EnrichedPackage,
    string[] Errors);

/// <summary>
/// AOT-safe contract for compiling C# Behavior Scripts and <see cref="AppPackage"/> sources out-of-process
/// inside the jailed <c>IntoChat.OS.Sandbox</c> worker (or in-memory test double on <c>TestOS</c>).
/// </summary>
public interface IBehaviorScriptCompiler
{
    static IBehaviorScriptCompiler? TestDefault { get; set; }

    Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(
        string scriptId,
        string csharpSource,
        CancellationToken ct = default);

    Task<CompiledAppPackage> CompilePackageAsync(
        AppPackage package,
        CancellationToken ct = default);

    async Task<BehaviorCapabilities> InspectBehaviorCapabilitiesAsync(
        string scriptId,
        string csharpSource,
        CancellationToken ct = default)
        => (await CompileBehaviorScriptAsync(scriptId, csharpSource, ct).ConfigureAwait(false)).Capabilities;
}

/// <summary>
/// Kernel-side zero-trust PE metadata verifier using pure BCL <see cref="PEReader"/> (100% Native AOT compatible, zero Roslyn).
/// Enforces the 1 MiB PE size cap, forbids <c>PinvokeImpl</c> native imports and explicit field overlap layouts,
/// and verifies every assembly reference against <see cref="SandboxAdmittedReferences"/> before the Kernel stores or deploys
/// any compiled assembly bytes returned by <c>IntoChat.OS.Sandbox</c>.
/// </summary>
public static class PeMetadataSafetyVerifier
{
    public const int MaxAssemblyBytes = 1024 * 1024;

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
            using var pe = new PEReader(ImmutableArray.Create(peBytes));
            if (!pe.HasMetadata)
            {
                return ["Compiled PE image does not contain CLI metadata."];
            }

            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                errors.Add("Compiled CLI metadata image is not a valid managed assembly.");
            }

            foreach (var asmRefHandle in reader.AssemblyReferences)
            {
                var asmRef = reader.GetAssemblyReference(asmRefHandle);
                var refName = reader.GetString(asmRef.Name);
                if (!SandboxAdmittedReferences.IsAssemblyAllowed(refName))
                {
                    errors.Add($"Referenced assembly '{refName}' is not permitted by SandboxAdmittedReferences.");
                }
            }

            foreach (var methodHandle in reader.MethodDefinitions)
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
                {
                    errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
                }
            }

            foreach (var typeHandle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(typeHandle);
                if ((type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout
                    && !IsCompilerPrivateSizedBlob(reader, type))
                {
                    errors.Add($"Explicit struct layout '{reader.GetString(type.Name)}' is restricted in behavior scripts.");
                }
            }
        }
        catch (BadImageFormatException ex)
        {
            errors.Add($"Malformed PE assembly metadata: {ex.Message}");
        }

        return [.. errors];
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
