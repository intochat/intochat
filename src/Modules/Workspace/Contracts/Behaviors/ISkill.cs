using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Behaviors;

/// <summary>
/// Thin registry contract for a single reactive C# skill (<c>workspace.skill</c>).
/// Stores the live C# behavior script alongside its Gherkin <c>.feature</c> BDD specification,
/// verification report, and consented contracts, while delegating live execution to <c>IBehaviorHost</c>.
/// </summary>
[NeuronAlias("workspace.skill"), DefaultNeuronType("workspace.skill")]
public interface ISkill
{
    /// <summary>Reads the current durable snapshot (C# source, Gherkin feature, version, mounted status) of this skill.</summary>
    [ReadOnlyCall]
    [Description("Read the live C# behavior script source, Gherkin .feature BDD test, version, and mounted status of a skill (pass skill id as key, e.g. 'ino/ino-router' or 'greeting-responder').")]
    [CoreTool]
    Task<SkillSnapshot> Read(CancellationToken ct = default);

    /// <summary>
    /// Compiles <paramref name="request"/>'s C# script, runs its Gherkin <c>.feature</c> specification
    /// in-memory via <see cref="ISkillVerifier"/> when present, and either hot-mounts on <c>IBehaviorHost</c>
    /// (when compiled, BDD-verified, and consented/owner-present) or stages a pending owner-consent revision.
    /// </summary>
    [Interleaves]
    [Description("Update or create a live C# reactive skill: compiles CSharpSource, runs optional Gherkin FeatureText in-memory on TestOS, and hot-mounts when verified and consented (or stages PendingRevision if new contract consent is needed).")]
    Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default);

    /// <summary>Approves a staged skill revision and hot-mounts it on <c>IBehaviorHost</c>.</summary>
    [Interleaves, PersonOnly]
    [Description("Owner-only: approve and hot-mount a staged pending skill revision.")]
    Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default);

    /// <summary>Unmounts this skill from <c>IBehaviorHost</c> while retaining its durable definition.</summary>
    [Interleaves, PersonOnly]
    [Description("Owner-only: unmount this skill from IBehaviorHost.")]
    Task<bool> Unmount(CancellationToken ct = default);

    /// <summary>
    /// Synchronizes an owner-installed Marketplace or packaged skill revision (C# source, Gherkin <c>.feature</c>,
    /// and consented contracts) into this skill's durable registry after <c>IBehaviorHost.Mount</c> succeeds.
    /// </summary>
    [Interleaves, PersonOnly]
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

/// <summary>
/// Pluggable in-memory BDD skill verifier (implemented over <c>InMemoryFeatureRunner</c> + <c>TestOS</c>).
/// </summary>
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
