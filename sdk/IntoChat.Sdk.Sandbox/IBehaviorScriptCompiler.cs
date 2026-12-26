using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Sdk.Sandbox;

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
