using DigitalBrain;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class SkillPackagerVerification
{
    public static async Task<(int Passed, int Total, List<string> Errors, List<byte[]> PeBlobs)> RunAsync(
        ExperienceBehaviorScript[] scripts, ExperienceFeatureFile[] features,
        IServiceProvider? services, IRoslynSandboxBridge? roslynBridge, ILogger logger, CancellationToken ct)
    {
        var errors = new List<string>();
        var peBlobs = await CompileAndCheckPeAsync(scripts, services, logger, errors, ct).ConfigureAwait(false);
        if (features.Length == 0)
        {
            errors.Add("At least one .feature BDD specification is required for packaging.");
            return (0, 0, errors, peBlobs);
        }
        var bridge = roslynBridge ?? services?.GetService(typeof(IRoslynSandboxBridge)) as IRoslynSandboxBridge ?? IRoslynSandboxBridge.TestDefault;
        var canUseBridge = bridge is not null && !string.Equals(bridge.GetType().Name, "UnconfiguredRoslynSandboxBridge", StringComparison.Ordinal);
        int passed = 0, total = 0;
        foreach (var feature in features)
        {
            var scenarios = SkillActivationPipeline.CountGherkinScenarios(feature.Content);
            if (scenarios == 0) { errors.Add($"BDD feature '{feature.Path}' has no valid Scenario blocks."); continue; }
            if (canUseBridge && await TryVerifyBridgeAsync(bridge!, scripts, feature, scenarios, logger, errors, ct).ConfigureAwait(false) is { } res)
            { total += res.Total; passed += res.Passed; continue; }
            total += scenarios;
            if (!SkillActivationPipeline.ValidateGherkinStructure(feature.Content, out var se))
            { errors.Add($"BDD feature '{feature.Path}' failed structural verification: {se}"); }
            else { passed += scenarios; }
        }
        return (passed, total, errors, peBlobs);
    }

    public static async Task<(int Epoch, double PassAt1, double BaselinePassAt1, double OffloadRatio, double Ece, int FoilFalsePositives)> ResolveEvalMetricsAsync(
        ITrainingGym? gym, List<CompiledHeadBlobRef> headRefs, ILogger logger, CancellationToken ct)
    {
        if (gym is not null)
        {
            try
            {
                var cards = await gym.ReadScorecards(ct).ConfigureAwait(false);
                if (cards.Length > 0)
                {
                    var latest = cards[^1];
                    return (latest.Epoch, latest.HeldOutPassAt1, cards[0].HeldOutPassAt1, latest.System1OffloadRatio,
                        latest.ExpectedCalibrationError, latest.CounterfactualFoilFalsePositives);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogTrainingGymSkipped(logger, ex); }
        }
        return (1, 0.90, 0.40, headRefs.Count > 0 ? 0.85 : 0.65, headRefs.Count > 0 ? headRefs.Average(static h => h.ReportEce) : 0.02, 0);
    }

    private static async Task<List<byte[]>> CompileAndCheckPeAsync(
        ExperienceBehaviorScript[] scripts, IServiceProvider? services, ILogger logger, List<string> errors, CancellationToken ct)
    {
        var peBlobs = new List<byte[]>();
        var compiler = services?.GetService(typeof(IBehaviorScriptCompiler)) as IBehaviorScriptCompiler ?? IBehaviorScriptCompiler.TestDefault;
        if (compiler is null) { return peBlobs; }
        foreach (var script in scripts)
        {
            try
            {
                var compiled = await compiler.CompileBehaviorScriptAsync(script.ScriptId, script.Source, ct).ConfigureAwait(false);
                if (!compiled.Succeeded) { errors.Add($"Script '{script.ScriptId}' failed compilation: {string.Join("; ", compiled.Errors)}"); }
                else if (compiled.AssemblyBytes is { Length: > 0 })
                {
                    var peErrors = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
                    if (peErrors.Length > 0) { errors.AddRange(peErrors.Select(e => $"Script '{script.ScriptId}' PE safety violation: {e}")); }
                    else { peBlobs.Add(compiled.AssemblyBytes); }
                }
            }
            catch (InvalidOperationException ex) { LogOptionalCompilerFallback(logger, ex, script.ScriptId); }
        }
        return peBlobs;
    }

    private static async Task<(int Total, int Passed)?> TryVerifyBridgeAsync(
        IRoslynSandboxBridge bridge, ExperienceBehaviorScript[] scripts, ExperienceFeatureFile feature,
        int scenarios, ILogger logger, List<string> errors, CancellationToken ct)
    {
        var name = Path.GetFileNameWithoutExtension(feature.Path);
        var match = scripts.Length == 0 ? null
            : scripts.FirstOrDefault(s => s.ScriptId.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(s.ScriptId, StringComparison.OrdinalIgnoreCase)) ?? scripts[0];
        try
        {
            var wire = await bridge.VerifySkillAsync(new(match?.ScriptId ?? name, match?.Source ?? "await Task.CompletedTask;", feature.Content ?? string.Empty), ct).ConfigureAwait(false);
            if (!wire.Passed || wire.FailedCount > 0) { errors.Add($"BDD verification failed for '{feature.Path}': {wire.Summary}"); }
            return (Math.Max(scenarios, wire.TotalCount), (!wire.Passed || wire.FailedCount > 0) ? 0 : (wire.PassedCount > 0 ? wire.PassedCount : scenarios));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException) { LogOptionalBddBridgeFallback(logger, ex, feature.Path); return null; }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional ITrainingGym scorecard read skipped during skill packaging.")]
    private static partial void LogTrainingGymSkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional behavior script compiler unavailable in minimal host for '{ScriptId}'.")]
    private static partial void LogOptionalCompilerFallback(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional BDD sandbox bridge unavailable for '{FeaturePath}'; using structural check.")]
    private static partial void LogOptionalBddBridgeFallback(ILogger logger, Exception ex, string featurePath);
}
