using System.ComponentModel;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Behaviors;

[NeuronAlias("workspace.skill"), DefaultNeuronType("workspace.skill")]
public interface ISkill
{
    [Orleans.Concurrency.ReadOnly]
    [Description("Read the live C# behavior script source, Gherkin .feature BDD test, version, and mounted status of a skill (pass skill id as key, e.g. 'ino/ino-router' or 'greeting-responder').")]
    Task<SkillSnapshot> Read(CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave]
    [Description("Update or create a live C# reactive skill: compiles CSharpSource, runs optional Gherkin FeatureText in-memory on TestOS, and hot-mounts when verified and consented (or stages PendingRevision if new contract consent is needed).")]
    Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave, PersonOnly]
    [Description("Owner-only: approve and hot-mount a staged pending skill revision.")]
    Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave, PersonOnly]
    [Description("Owner-only: unmount this skill from IBehaviorHost.")]
    Task<bool> Unmount(CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave, PersonOnly]
    Task<SkillSnapshot> SyncInstalled(SkillInstalledSeed seed, CancellationToken ct = default);
}

public sealed record SkillInstalledSeed(
    string Title,
    string Summary,
    string CSharpSource,
    string FeatureText,
    string Sha256,
    string[] ConsentedContracts);

public sealed record SkillSnapshot(
    string SkillId,
    string Title,
    string Summary,
    int Version,
    string CSharpSource,
    string FeatureText,
    string Sha256,
    bool IsMounted,
    string[] SubscribedSignals,
    string[] ScopedContracts,
    string[] ConsentedContracts,
    SkillVerificationReport? LastVerification,
    PendingSkillRevision? PendingRevision,
    DateTimeOffset? UpdatedAt);

public sealed record PendingSkillRevision(
    string Title,
    string Summary,
    string CSharpSource,
    string FeatureText,
    string Sha256,
    string[] SubscribedSignals,
    string[] ScopedContracts,
    string[] UnconsentedContracts,
    SkillVerificationReport? Verification);

public sealed record SkillEvolutionRequest(
    string CSharpSource,
    string? FeatureText = null,
    string? Title = null,
    string? Summary = null,
    bool AutoMountWhenVerified = true);

public sealed record SkillEvolutionOutcome(
    bool Compiled,
    bool Verified,
    bool Mounted,
    bool RequiresOwnerConsent,
    int Version,
    string Sha256,
    string[] SubscribedSignals,
    string[] ScopedContracts,
    string[] UnconsentedContracts,
    string[] Diagnostics,
    SkillVerificationReport? Verification);

public sealed record SkillVerificationReport(
    string SkillId,
    string FeatureName,
    bool Passed,
    int TotalScenarios,
    int PassedScenarios,
    int FailedScenarios,
    double ElapsedMs,
    string Summary,
    SkillScenarioVerification[] Scenarios);

public sealed record SkillScenarioVerification(
    string ScenarioName,
    bool Passed,
    double ElapsedMs,
    string? FailureMessage,
    string[] JournaledSignals);

public interface ISkillVerifier
{
    Task<SkillVerificationReport> VerifyAsync(
        string skillId,
        string csharpSource,
        string featureText,
        CancellationToken ct = default);
}

[Signal("workspace.skill.evolved")]
public sealed record SkillEvolved(
    string SkillId,
    int Version,
    string Sha256,
    bool Mounted) : Signal;
