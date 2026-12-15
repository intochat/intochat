using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Out-of-process <see cref="IBehaviorScriptCompiler"/> delegating Roslyn compilation to the jailed
/// <c>IntoChat.OS.Sandbox</c> worker over <see cref="IRoslynSandboxBridge"/>, then re-verifying SHA-256,
/// 1 MiB PE cap, zero P/Invoke, and <c>SandboxAdmittedReferences</c> inside the Kernel via <see cref="PeMetadataSafetyVerifier"/>.
/// </summary>
internal sealed class SandboxBridgeBehaviorScriptCompiler(IRoslynSandboxBridge bridge) : IBehaviorScriptCompiler
{
    public async Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(
        string scriptId,
        string csharpSource,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var source = csharpSource ?? string.Empty;
        var expectedSha = BehaviorScriptCompilation.ComputeSha256(source);

        if (string.IsNullOrWhiteSpace(source))
        {
            var emptyCaps = new BehaviorCapabilities(scriptId, expectedSha, [], [], [], IsValid: false, ["Behavior script source cannot be empty."]);
            return new BehaviorScriptCompilation(false, [], [], emptyCaps, emptyCaps.ValidationErrors);
        }

        var fileName = $"{SanitizeScriptFileName(scriptId)}.cs";
        var response = await bridge.CompileBehaviorAsync(
            new CompileScriptWireRequest(
                scriptId,
                [new SourceFileEntry(fileName, source)],
                IsPackage: false),
            ct).ConfigureAwait(false);

        if (!response.Succeeded || string.IsNullOrWhiteSpace(response.AssemblyBase64))
        {
            var errors = response.Errors is { Length: > 0 } ? response.Errors : ["Behavior script compilation failed in Sandbox worker."];
            var failedCaps = new BehaviorCapabilities(
                scriptId,
                expectedSha,
                response.ScopedContracts ?? [],
                response.SubscribedSignals ?? [],
                response.PersonOnlyCalls ?? [],
                IsValid: false,
                errors);
            return new BehaviorScriptCompilation(false, [], [], failedCaps, errors);
        }

        byte[] peBytes;
        try
        {
            peBytes = Convert.FromBase64String(response.AssemblyBase64);
        }
        catch (FormatException ex)
        {
            string[] decodeErr = [$"Sandbox returned invalid base64 PE payload: {ex.Message}"];
            var badCaps = new BehaviorCapabilities(scriptId, expectedSha, [], [], [], IsValid: false, decodeErr);
            return new BehaviorScriptCompilation(false, [], [], badCaps, decodeErr);
        }

        var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (!string.Equals(response.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            peViolations = [.. peViolations, $"Sandbox compilation SHA-256 mismatch (expected '{expectedSha}', received '{response.Sha256}')."];
        }

        if (peViolations.Length > 0)
        {
            var rejectedCaps = new BehaviorCapabilities(
                scriptId,
                expectedSha,
                response.ScopedContracts ?? [],
                response.SubscribedSignals ?? [],
                response.PersonOnlyCalls ?? [],
                IsValid: false,
                peViolations);
            return new BehaviorScriptCompilation(false, [], [], rejectedCaps, peViolations);
        }

        var validCaps = new BehaviorCapabilities(
            scriptId,
            expectedSha,
            response.ScopedContracts ?? [],
            response.SubscribedSignals ?? [],
            response.PersonOnlyCalls ?? [],
            IsValid: true,
            []);
        return new BehaviorScriptCompilation(true, peBytes, [], validCaps, []);
    }

    public async Task<CompiledAppPackage> CompilePackageAsync(
        AppPackage package,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        var csFiles = package.SourceFiles
            .Where(static file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static file => file.Path, StringComparer.Ordinal)
            .Select(static file => new SourceFileEntry(file.Path, file.Code))
            .ToArray();
        if (csFiles.Length == 0)
        {
            return new CompiledAppPackage(false, [], null, ["Package contains no C# source files."]);
        }

        var expectedSha = BehaviorScriptCompilation.ComputeSha256(string.Join('\0', csFiles.Select(static f => f.Code)));
        var response = await bridge.CompileBehaviorAsync(
            new CompileScriptWireRequest(package.Key, csFiles, IsPackage: true),
            ct).ConfigureAwait(false);

        if (!response.Succeeded || string.IsNullOrWhiteSpace(response.AssemblyBase64))
        {
            var errors = response.Errors is { Length: > 0 } ? response.Errors : ["Package compilation failed in Sandbox worker."];
            return new CompiledAppPackage(false, [], null, errors);
        }

        byte[] peBytes;
        try
        {
            peBytes = Convert.FromBase64String(response.AssemblyBase64);
        }
        catch (FormatException ex)
        {
            return new CompiledAppPackage(false, [], null, [$"Sandbox returned invalid base64 PE payload: {ex.Message}"]);
        }

        var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (!string.Equals(response.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            peViolations = [.. peViolations, $"Sandbox package compilation SHA-256 mismatch (expected '{expectedSha}', received '{response.Sha256}')."];
        }

        if (peViolations.Length > 0)
        {
            return new CompiledAppPackage(false, [], null, peViolations);
        }

        var enriched = package with
        {
            Needs = new AppPackageNeeds(
                [],
                response.SubscribedSignals ?? [],
                [],
                []),
        };
        var digest = AppPackage.ComputeDigest(
            enriched.Key,
            enriched.Version,
            enriched.SourceFiles,
            enriched.DefaultSettingsJson);
        return new CompiledAppPackage(true, peBytes, enriched with { Digest = digest }, []);
    }

    private static string SanitizeScriptFileName(string scriptId)
    {
        var chars = scriptId.Trim().Select(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray();
        return chars.Length == 0 ? "BehaviorScript" : new string(chars);
    }
}
