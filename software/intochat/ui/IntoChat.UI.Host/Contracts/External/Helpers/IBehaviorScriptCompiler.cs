using System.Security.Cryptography;
using System.Text;
using IntoChat.Modules.Apps.Scripts;

namespace IntoChat.Modules.Apps;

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

public sealed record CompiledAppPackage(
    bool Succeeded,
    byte[] AssemblyBytes,
    AppPackage? EnrichedPackage,
    string[] Errors);

public interface IBehaviorScriptCompiler
{
    internal static IBehaviorScriptCompiler? TestDefault { get; set; }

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
