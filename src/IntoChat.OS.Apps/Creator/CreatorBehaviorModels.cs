using DigitalBrain;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// A reactive C# skill edited, inspected, tested, or mounted inside Creator
/// (hydrated from <see cref="ISkill"/> and <see cref="IBehaviorHost"/>).
/// </summary>
[GenerateSerializer, Alias("creator.behavior-entry")]
public sealed record CreatorBehaviorEntry(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string ExperienceId,
    [property: Id(3)] string Origin,
    [property: Id(4)] string FeatureText,
    [property: Id(5)] string CSharpSource,
    [property: Id(6)] string Sha256,
    [property: Id(7)] string[] ScopedContracts,
    [property: Id(8)] string[] SubscribedSignals,
    [property: Id(9)] string[] PersonOnlyCalls,
    [property: Id(10)] bool IsValid,
    [property: Id(11)] string[] ValidationErrors,
    [property: Id(12)] bool IsMounted = false,
    [property: Id(13)] BehaviorMountStatus? MountStatus = null,
    [property: Id(14)] string? MountedSha256 = null,
    [property: Id(15)] string? LastError = null,
    [property: Id(16)] long ProcessedCount = 0,
    [property: Id(17)] bool HasUnsavedEdits = false,
    [property: Id(18)] int Version = 1,
    [property: Id(19)] string[]? ConsentedContracts = null,
    [property: Id(20)] PendingSkillRevision? PendingRevision = null)
{
    public string FileName => ScriptId.Contains('/', StringComparison.Ordinal)
        ? ScriptId[(ScriptId.LastIndexOf('/') + 1)..] + ".cs"
        : ScriptId + ".cs";

    public string FeatureFileName => ScriptId.Contains('/', StringComparison.Ordinal)
        ? ScriptId[(ScriptId.LastIndexOf('/') + 1)..] + ".feature"
        : ScriptId + ".feature";

    public bool IsSystemSkill => ScriptId.StartsWith("ino/", StringComparison.OrdinalIgnoreCase);

    public bool NeedsAttention => PendingRevision is not null || MountStatus == BehaviorMountStatus.Faulted;
}

/// <summary>Deterministic execution result for a single Gherkin step.</summary>
[GenerateSerializer, Alias("creator.step-result")]
public sealed record CreatorStepResult(
    [property: Id(0)] string Keyword,
    [property: Id(1)] string Text,
    [property: Id(2)] int LineNumber,
    [property: Id(3)] bool Passed,
    [property: Id(4)] double ElapsedMs,
    [property: Id(5)] string? FailureMessage = null);

/// <summary>Deterministic execution result for a single Gherkin scenario.</summary>
[GenerateSerializer, Alias("creator.scenario-result")]
public sealed record CreatorScenarioResult(
    [property: Id(0)] string ScenarioName,
    [property: Id(1)] bool Passed,
    [property: Id(2)] double ElapsedMs,
    [property: Id(3)] string? FailureMessage,
    [property: Id(4)] CreatorStepResult[] Steps,
    [property: Id(5)] string[] CausalTrace);

/// <summary>Aggregate execution report for running a <c>.feature</c> specification against its C# behavior script.</summary>
[GenerateSerializer, Alias("creator.scenario-run-report")]
public sealed record CreatorScenarioRunReport(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string FeatureName,
    [property: Id(2)] bool Passed,
    [property: Id(3)] int TotalCount,
    [property: Id(4)] int PassedCount,
    [property: Id(5)] int FailedCount,
    [property: Id(6)] double ElapsedMs,
    [property: Id(7)] string Summary,
    [property: Id(8)] CreatorScenarioResult[] Scenarios);

/// <summary>State for the 3-step Experience Packaging &amp; Share sheet flow.</summary>
[GenerateSerializer, Alias("creator.share-sheet")]
public sealed record CreatorShareSheetState(
    [property: Id(0)] bool IsOpen = false,
    [property: Id(1)] int Step = 1,
    [property: Id(2)] string PublisherHandle = "local",
    [property: Id(3)] string ExperienceId = "custom-experience",
    [property: Id(4)] string Title = "Custom Experience",
    [property: Id(5)] string Description = "Packaged deterministic Brain behaviors and Reqnroll specifications.",
    [property: Id(6)] string Version = "1.0.0",
    string[]? IncludedScriptIds = null,
    string[]? RequiredRights = null,
    string[]? SubscribedSignals = null,
    [property: Id(10)] string? PublishedDigest = null,
    [property: Id(11)] string? PublishedPostId = null,
    [property: Id(12)] string? Error = null)
{
    [Id(7)]
    public string[] IncludedScriptIds { get; init; } = IncludedScriptIds ?? [];

    [Id(8)]
    public string[] RequiredRights { get; init; } = RequiredRights ?? [];

    [Id(9)]
    public string[] SubscribedSignals { get; init; } = SubscribedSignals ?? [];

    public string FullHandle
    {
        get
        {
            var pub = string.IsNullOrWhiteSpace(PublisherHandle) ? "local" : PublisherHandle.Trim().Trim('/');
            var exp = string.IsNullOrWhiteSpace(ExperienceId) ? "experience" : ExperienceId.Trim().Trim('/');
            return exp.Contains('/', StringComparison.Ordinal) ? exp : $"{pub}/{exp}";
        }
    }
}

// ── Typed Creator v2 Workbench Signals ────────────────────────────────────────

[Signal("creator.select-behavior")]
public sealed record CreatorSelectBehavior(string? ScriptId = null) : Signal;

[Signal("creator.new-behavior")]
public sealed record CreatorNewBehavior(string? ScriptId = null, string? ExperienceId = null) : Signal;

[Signal("creator.edit-behavior-feature")]
public sealed record CreatorEditBehaviorFeature(string? ScriptId = null, string? Value = null) : Signal;

[Signal("creator.edit-behavior-script")]
public sealed record CreatorEditBehaviorScript(string? ScriptId = null, string? Value = null) : Signal;

[Signal("creator.toggle-script-editor")]
public sealed record CreatorToggleScriptEditor(bool? Show = null) : Signal;

[Signal("creator.run-scenarios")]
public sealed record CreatorRunScenarios(
    string? ScriptId = null,
    string? FeatureText = null,
    string? CSharpSource = null) : Signal;

[Signal("creator.hot-mount")]
public sealed record CreatorHotMountBehavior(
    string? ScriptId = null,
    string? ExperienceId = null) : Signal;

[Signal("creator.unmount-behavior")]
public sealed record CreatorUnmountBehavior(string? ScriptId = null) : Signal;

[Signal("creator.open-share-sheet")]
public sealed record CreatorOpenShareExperienceSheet(
    string? ExperienceId = null,
    string? Publisher = null) : Signal;

[Signal("creator.share-sheet-step")]
public sealed record CreatorShareSheetStep(
    int Step = 0,
    string? Action = null) : Signal;

[Signal("creator.edit-share-field")]
public sealed record CreatorEditShareField(
    string? Field = null,
    string? Value = null) : Signal;

[Signal("creator.publish-experience")]
public sealed record CreatorPublishExperienceBundle(
    string? Handle = null,
    string? Title = null,
    string? Description = null,
    string? Version = null,
    string[]? ScriptIds = null) : Signal;

[Signal("creator.select-skill-tab")]
public sealed record CreatorSelectSkillTab(string? Tab = null) : Signal;

[Signal("creator.approve-skill")]
public sealed record CreatorApproveSkill(string? ScriptId = null) : Signal;

[Signal("creator.set-sidebar-tab")]
public sealed record CreatorSetSidebarTab(string? Tab = null) : Signal;

[Signal("creator.search-skills")]
public sealed record CreatorSearchSkills(string? Value = null) : Signal;

[Signal("creator.select-marketplace-skill")]
public sealed record CreatorSelectMarketplaceSkill(string? ExperienceId = null) : Signal;

[Signal("creator.install-marketplace-skill")]
public sealed record CreatorInstallMarketplaceSkill(
    string? ExperienceId = null,
    string? ApprovedSha256 = null) : Signal;

[Signal("creator.uninstall-marketplace-skill")]
public sealed record CreatorUninstallMarketplaceSkill(string? ExperienceId = null) : Signal;
