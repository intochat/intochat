using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.Apps.Behaviors;

[GenerateSerializer, Alias("workspace.skill-scenario-verification")]
internal sealed record StoredSkillScenarioVerification(
    [property: Id(0)] string ScenarioName,
    [property: Id(1)] bool Passed,
    [property: Id(2)] double ElapsedMs,
    [property: Id(3)] string? FailureMessage,
    [property: Id(4)] string[] JournaledSignals)
{
    public SkillScenarioVerification ToContract() => new(ScenarioName, Passed, ElapsedMs, FailureMessage, JournaledSignals ?? []);
    public static StoredSkillScenarioVerification FromContract(SkillScenarioVerification item)
        => new(item.ScenarioName, item.Passed, item.ElapsedMs, item.FailureMessage, item.JournaledSignals);
}

[GenerateSerializer, Alias("workspace.skill-verification-report")]
internal sealed record StoredSkillVerificationReport(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string FeatureName,
    [property: Id(2)] bool Passed,
    [property: Id(3)] int TotalScenarios,
    [property: Id(4)] int PassedScenarios,
    [property: Id(5)] int FailedScenarios,
    [property: Id(6)] double ElapsedMs,
    [property: Id(7)] string Summary,
    [property: Id(8)] StoredSkillScenarioVerification[] Scenarios)
{
    public SkillVerificationReport ToContract()
        => new(SkillId, FeatureName, Passed, TotalScenarios, PassedScenarios, FailedScenarios, ElapsedMs, Summary,
            [.. (Scenarios ?? []).Select(static s => s.ToContract())]);

    public static StoredSkillVerificationReport FromContract(SkillVerificationReport report)
        => new(report.SkillId, report.FeatureName, report.Passed, report.TotalScenarios, report.PassedScenarios,
            report.FailedScenarios, report.ElapsedMs, report.Summary,
            [.. (report.Scenarios ?? []).Select(StoredSkillScenarioVerification.FromContract)]);
}

[GenerateSerializer, Alias("workspace.skill-pending-revision")]
internal sealed record StoredPendingSkillRevision(
    [property: Id(0)] string Title,
    [property: Id(1)] string Summary,
    [property: Id(2)] string CSharpSource,
    [property: Id(3)] string FeatureText,
    [property: Id(4)] string Sha256,
    [property: Id(5)] string[] SubscribedSignals,
    [property: Id(6)] string[] ScopedContracts,
    [property: Id(7)] string[] UnconsentedContracts,
    [property: Id(8)] StoredSkillVerificationReport? Verification)
{
    public PendingSkillRevision ToContract()
        => new(Title, Summary, CSharpSource, FeatureText, Sha256, SubscribedSignals ?? [], ScopedContracts ?? [],
            UnconsentedContracts ?? [], Verification?.ToContract());
}

[GenerateSerializer, Alias("workspace.skill-state")]
internal sealed record SkillRegistryState(
    [property: Id(0)] string Title,
    [property: Id(1)] string Summary,
    [property: Id(2)] int Version,
    [property: Id(3)] string CSharpSource,
    [property: Id(4)] string FeatureText,
    [property: Id(5)] string Sha256,
    [property: Id(6)] string[] SubscribedSignals,
    [property: Id(7)] string[] ScopedContracts,
    [property: Id(8)] string[] ConsentedContracts,
    [property: Id(9)] StoredSkillVerificationReport? LastVerification,
    [property: Id(10)] StoredPendingSkillRevision? PendingRevision,
    [property: Id(11)] DateTimeOffset? UpdatedAt)
{
    public SkillRegistryState() : this(string.Empty, string.Empty, 0, string.Empty, string.Empty, string.Empty, [], [], [], null, null, null) { }
}
