using IntoChat.Modules.Apps.Scripts;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Modules.Apps;

internal sealed class SandboxBridgeBehaviorScriptCompiler(IRoslynSandboxBridge bridge) : IBehaviorScriptCompiler
{
    public async Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var source = csharpSource ?? string.Empty;
        var expectedSha = BehaviorScriptCompilation.ComputeSha256(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            var empty = new BehaviorCapabilities(scriptId, expectedSha, [], [], [], false, ["Behavior script source cannot be empty."]);
            return new(false, [], [], empty, empty.ValidationErrors);
        }
        var response = await bridge.CompileBehaviorAsync(new(scriptId, [new($"{SanitizeScriptFileName(scriptId)}.cs", source)], false), ct).ConfigureAwait(false);
        if (!response.Succeeded || string.IsNullOrWhiteSpace(response.AssemblyBase64))
        {
            var errs = response.Errors is { Length: > 0 } ? response.Errors : ["Behavior script compilation failed in Sandbox worker."];
            return new(false, [], [], new(scriptId, expectedSha, response.ScopedContracts ?? [], response.SubscribedSignals ?? [], response.PersonOnlyCalls ?? [], false, errs), errs);
        }
        var (peBytes, violations) = VerifyPeResponse(response, expectedSha, "Sandbox compilation");
        if (violations.Length > 0)
        {
            return new(false, [], [], new(scriptId, expectedSha, response.ScopedContracts ?? [], response.SubscribedSignals ?? [], response.PersonOnlyCalls ?? [], false, violations), violations);
        }
        return new(true, peBytes, [], new(scriptId, expectedSha, response.ScopedContracts ?? [], response.SubscribedSignals ?? [], response.PersonOnlyCalls ?? [], true, []), []);
    }

    public async Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        var csFiles = package.SourceFiles.Where(static f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static f => f.Path, StringComparer.Ordinal).Select(static f => new SourceFileEntry(f.Path, f.Code)).ToArray();
        if (csFiles.Length == 0) { return new(false, [], null, ["Package contains no C# source files."]); }
        var expectedSha = BehaviorScriptCompilation.ComputeSha256(string.Join('\0', csFiles.Select(static f => f.Code)));
        var response = await bridge.CompileBehaviorAsync(new(package.Key, csFiles, true), ct).ConfigureAwait(false);
        if (!response.Succeeded || string.IsNullOrWhiteSpace(response.AssemblyBase64))
        {
            return new(false, [], null, response.Errors is { Length: > 0 } ? response.Errors : ["Package compilation failed in Sandbox worker."]);
        }
        var (peBytes, violations) = VerifyPeResponse(response, expectedSha, "Sandbox package compilation");
        if (violations.Length > 0) { return new(false, [], null, violations); }
        var enriched = package with { Needs = new([], response.SubscribedSignals ?? [], [], []) };
        return new(true, peBytes, enriched with { Digest = AppPackage.ComputeDigest(enriched.Key, enriched.Version, enriched.SourceFiles, enriched.DefaultSettingsJson) }, []);
    }

    private static (byte[] PeBytes, string[] Violations) VerifyPeResponse(CompileScriptWireResponse response, string expectedSha, string label)
    {
        byte[] peBytes;
        try { peBytes = Convert.FromBase64String(response.AssemblyBase64!); }
        catch (FormatException ex) { return ([], [$"Sandbox returned invalid base64 PE payload: {ex.Message}"]); }
        var violations = IntoChat.Provisioning.Sandbox.PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (!string.Equals(response.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            violations = [.. violations, $"{label} SHA-256 mismatch (expected '{expectedSha}', received '{response.Sha256}')."];
        }
        return (peBytes, violations);
    }

    private static string SanitizeScriptFileName(string scriptId)
    {
        var chars = scriptId.Trim().Select(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray();
        return chars.Length == 0 ? "BehaviorScript" : new string(chars);
    }
}
