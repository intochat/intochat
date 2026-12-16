using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// <see cref="ISkillVerifier"/> adapter over <see cref="CreatorBehaviorVerifier"/> and <see cref="IRoslynSandboxBridge"/>
/// so both Ino self-programming (<see cref="ISkill.Evolve"/>) and CreatorApp delegate Gherkin verification to
/// <c>IntoChat.OS.Sandbox</c> without <c>IntoChat.OS.Core</c> referencing <c>DigitalBrain.Testing.Bdd</c>.
/// </summary>
public sealed class CreatorSkillVerifier : ISkillVerifier
{
    private readonly ILogger _logger;
    private readonly IRoslynSandboxBridge? _roslynBridge;

    public CreatorSkillVerifier() : this(null, null) { }

    public CreatorSkillVerifier(ILogger<CreatorSkillVerifier>? logger) : this(logger, null) { }

    [ActivatorUtilitiesConstructor]
    public CreatorSkillVerifier(
        ILogger<CreatorSkillVerifier>? logger = null,
        IRoslynSandboxBridge? roslynBridge = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<CreatorSkillVerifier>.Instance;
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
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(trimmedId, source);
        var sha = CreatorBehaviorCatalog.ComputeSha256(source);
        var isValid = !string.IsNullOrWhiteSpace(source);
        var caps = new BehaviorCapabilities(
            trimmedId,
            sha,
            [.. summary.Capabilities],
            [.. summary.Triggers],
            [],
            isValid,
            isValid ? [] : ["Behavior script source cannot be empty."]);

        var report = await CreatorBehaviorVerifier.RunAsync(
            trimmedId,
            featureText ?? string.Empty,
            source,
            caps,
            ct,
            _logger,
            _roslynBridge).ConfigureAwait(false);

        return new SkillVerificationReport(
            SkillId: report.ScriptId,
            FeatureName: report.FeatureName,
            Passed: report.Passed,
            TotalScenarios: report.TotalCount,
            PassedScenarios: report.PassedCount,
            FailedScenarios: report.FailedCount,
            ElapsedMs: report.ElapsedMs,
            Summary: report.Summary,
            Scenarios: report.Scenarios.Select(static s => new SkillScenarioVerification(
                s.ScenarioName,
                s.Passed,
                s.ElapsedMs,
                s.FailureMessage,
                s.CausalTrace)).ToArray());
    }
}
