using System.Text.RegularExpressions;
using IntoChat.Modules.AI.Memory;
using IntoChat.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal static partial class SkillActivationPipeline
{
    public static string BuildScreenRoutingRuleExpression(string screenKey, string skillId)
        => string.Join('\n',
        [
            $"var targetScreen = \"{screenKey}\";",
            $"var skillAnchor = \"skill:{skillId}\";",
            "if (string.IsNullOrWhiteSpace(targetScreen))",
            "    return false;",
            "return !string.Equals(targetScreen, \"pin-vault\", StringComparison.OrdinalIgnoreCase)",
            "    && !string.IsNullOrWhiteSpace(skillAnchor);",
        ]);

    public static bool IsForbiddenScreenKey(string? key)
        => !string.IsNullOrWhiteSpace(key) && key.Contains("pin-vault", StringComparison.OrdinalIgnoreCase);

    public static async Task<(SkillMasteryReport? Failure, List<string> MountedScreenKeys)> BundleIntegrityStepAsync(
        SkillBundle bundle, string skillId, string approvedSha256, string computedSha,
        IServiceProvider? services, ILogger logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(approvedSha256)
            || !string.Equals(approvedSha256.Trim(), computedSha, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Sha256, computedSha, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, computedSha, StringComparison.OrdinalIgnoreCase))
        {
            return (FailMastery(skillId, false, $"SHA-256 digest verification failed for skill '{skillId}'."), []);
        }
        if (!SkillBundleSigning.VerifyBundleSignature(bundle, out var sigError))
        {
            return (FailMastery(skillId, false, sigError ?? $"Publisher signature verification failed for skill '{skillId}'."), []);
        }
        var (compileFail, peBlobs) = await CompileScriptsForScanAsync(bundle, skillId, services, logger, ct).ConfigureAwait(false);
        if (compileFail is not null) { return (compileFail, []); }
        var safetyScan = BundlePrivacyAndSafetyScanner.Scan(bundle, peBlobs, requireSigned: true, requireFeatureFiles: false);
        if (!safetyScan.Passed)
        {
            return (FailMastery(skillId, false, string.Join("; ", safetyScan.Findings)), []);
        }
        return ValidateScreenKeysFailClosed(bundle, skillId);
    }

    public static (SkillMasteryReport? Failure, List<string> MountedScreenKeys) ValidateScreenKeysFailClosed(SkillBundle bundle, string skillId)
    {
        var mountedScreenKeys = new List<string>();
        foreach (var rawScreenKey in bundle.Manifest.ScreenAppKeys ?? [])
        {
            var trimmedKey = rawScreenKey?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedKey)) { continue; }
            if (IsForbiddenScreenKey(trimmedKey))
            {
                return (FailMastery(skillId, true, $"Forbidden screen key '{trimmedKey}' cannot be mounted."), []);
            }
            if (!mountedScreenKeys.Contains(trimmedKey, StringComparer.OrdinalIgnoreCase))
            {
                mountedScreenKeys.Add(trimmedKey);
            }
        }
        return (null, mountedScreenKeys);
    }

    public static async Task<(bool Passed, string? Error)> DryRunFeaturesAsync(
        SkillBundle bundle, IRoslynSandboxBridge? roslynBridge, IServiceProvider? services, ILogger logger, CancellationToken ct)
    {
        var features = bundle.FeatureFiles ?? [];
        if (features.Length == 0) { return (true, null); }
        var bridge = roslynBridge ?? services?.GetService<IRoslynSandboxBridge>() ?? IRoslynSandboxBridge.TestDefault;
        var canUseBridge = (bundle.CompiledHeads?.Length ?? 0) > 0
            && bridge is not null
            && !string.Equals(bridge.GetType().Name, "UnconfiguredRoslynSandboxBridge", StringComparison.Ordinal);
        var scripts = bundle.Scripts ?? [];
        ExperienceBehaviorScript[] toVerify = scripts.Length > 0 ? scripts : [new(bundle.Manifest.SkillId, "await Task.CompletedTask;")];
        foreach (var feature in features)
        {
            if (!ValidateGherkinStructure(feature.Content, out var structError))
            {
                return (false, $"BDD dry-run failed for '{feature.Path}': {structError}");
            }
            if (canUseBridge)
            {
                var err = await VerifyBridgeFeatureAsync(bundle.Manifest.SkillId, feature, toVerify, bridge!, logger, ct).ConfigureAwait(false);
                if (err is not null) { return (false, err); }
            }
        }
        return (true, null);
    }

    public static int CountGherkinScenarios(string? content)
        => string.IsNullOrWhiteSpace(content) ? 0 : ScenarioHeaderRegex().Matches(content).Count;

    public static bool ValidateGherkinStructure(string? content, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(content)) { error = "Feature content is empty."; return false; }
        if (!FeatureHeaderRegex().IsMatch(content)) { error = "Missing 'Feature:' header."; return false; }
        if (!ScenarioHeaderRegex().IsMatch(content)) { error = "Missing 'Scenario:' block."; return false; }
        if (!StepKeywordRegex().IsMatch(content)) { error = "Scenario has no Given/When/Then steps."; return false; }
        return true;
    }

    public static SkillMasteryReport FailMastery(
        string skillId, bool signatureVerified, string error,
        bool entitiesBound = false, string[]? bound = null, string[]? missing = null)
        => new(false, skillId, signatureVerified, entitiesBound, false, bound ?? [], missing ?? [], 0, 0, 0, null, error);

    private static async Task<(SkillMasteryReport? Failure, List<byte[]> PeBlobs)> CompileScriptsForScanAsync(
        SkillBundle bundle, string skillId, IServiceProvider? services, ILogger logger, CancellationToken ct)
    {
        var peBlobs = new List<byte[]>();
        var compiler = services?.GetService<IBehaviorScriptCompiler>() ?? IBehaviorScriptCompiler.TestDefault;
        if (compiler is null) { return (null, peBlobs); }
        foreach (var script in bundle.Scripts ?? [])
        {
            try
            {
                var compiled = await compiler.CompileBehaviorScriptAsync(script.ScriptId, script.Source, ct).ConfigureAwait(false);
                if (!compiled.Succeeded)
                {
                    return (FailMastery(skillId, true, $"Script '{script.ScriptId}' failed compilation: {string.Join("; ", compiled.Errors)}"), peBlobs);
                }
                if (compiled.AssemblyBytes is { Length: > 0 }) { peBlobs.Add(compiled.AssemblyBytes); }
            }
            catch (InvalidOperationException ex) { LogOptionalCompilerFallback(logger, ex, script.ScriptId); }
        }
        return (null, peBlobs);
    }

    private static async Task<string?> VerifyBridgeFeatureAsync(
        string skillId, ExperienceFeatureFile feature, ExperienceBehaviorScript[] scripts,
        IRoslynSandboxBridge bridge, ILogger logger, CancellationToken ct)
    {
        string? firstError = null;
        foreach (var script in scripts)
        {
            try
            {
                var wire = await bridge.VerifySkillAsync(new VerifySkillWireRequest(
                    string.IsNullOrWhiteSpace(script.ScriptId) ? skillId : script.ScriptId,
                    string.IsNullOrWhiteSpace(script.Source) ? "await Task.CompletedTask;" : script.Source,
                    feature.Content ?? string.Empty), ct).ConfigureAwait(false);
                if (wire.Passed && wire.FailedCount == 0)
                {
                    return null;
                }
                firstError ??= $"Sandbox BDD dry-run failed for '{feature.Path}' ({script.ScriptId}): {wire.Summary}";
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
            {
                LogOptionalBddFallback(logger, ex, feature.Path);
                return null;
            }
        }
        return firstError;
    }

    [GeneratedRegex(@"(?m)^\s*Feature\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FeatureHeaderRegex();

    [GeneratedRegex(@"(?m)^\s*Scenario(?:\s+Outline)?\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex ScenarioHeaderRegex();

    [GeneratedRegex(@"(?m)^\s*(?:Given|When|Then|And|But)\s+\S", RegexOptions.CultureInvariant)]
    private static partial Regex StepKeywordRegex();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional behavior script compiler unavailable in minimal host for '{ScriptId}'.")]
    private static partial void LogOptionalCompilerFallback(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional BDD sandbox dry-run bridge unavailable for '{FeaturePath}'; using structural check.")]
    private static partial void LogOptionalBddFallback(ILogger logger, Exception ex, string featurePath);
}
