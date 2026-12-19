using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

public sealed class CreatorSkillVerifier : ISkillVerifier
{
    private readonly ILogger _logger;
    private readonly IRoslynSandboxBridge? _roslynBridge;

    [ActivatorUtilitiesConstructor]
    public CreatorSkillVerifier(
        ILogger<CreatorSkillVerifier> logger,
        IRoslynSandboxBridge? roslynBridge = null)
    {
        _logger = logger;
        _roslynBridge = roslynBridge;
    }

    public async Task<SkillVerificationReport> VerifyAsync(
        string skillId,
        string csharpSource,
        string featureText,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var trimmedId = skillId.Trim();
        var source = csharpSource ?? string.Empty;
        var caps = BuildCapabilities(trimmedId, source);
        var report = await CreatorBehaviorVerifier.RunAsync(trimmedId, featureText ?? string.Empty, source, caps, ct, _logger, _roslynBridge).ConfigureAwait(false);
        var scenarios = report.Scenarios.Select(static s => new SkillScenarioVerification(s.ScenarioName, s.Passed, s.ElapsedMs, s.FailureMessage, s.CausalTrace)).ToArray();
        return new SkillVerificationReport(report.ScriptId, report.FeatureName, report.Passed, report.TotalCount, report.PassedCount, report.FailedCount, report.ElapsedMs, report.Summary, scenarios);
    }

    private static BehaviorCapabilities BuildCapabilities(string trimmedId, string source)
    {
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(trimmedId, source);
        var isValid = !string.IsNullOrWhiteSpace(source);
        return new BehaviorCapabilities(
            trimmedId, CreatorBehaviorCatalog.ComputeSha256(source), [.. summary.Capabilities], [.. summary.Triggers], [],
            isValid, isValid ? [] : ["Behavior script source cannot be empty."]);
    }
}
