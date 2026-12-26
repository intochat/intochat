using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;
using Orleans.Concurrency;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox
{
    [JsonConverter(typeof(JsonStringEnumConverter<BehaviorMountStatus>))]
    [GenerateSerializer, Alias("behavior.mount-status")]
    public enum BehaviorMountStatus
    {
        Mounted = 0,
        Running = 1,
        Draining = 2,
        Faulted = 3,
    }

    [GenerateSerializer, Alias("behavior.capabilities")]
    public sealed record BehaviorCapabilities(
        [property: Id(0)] string ScriptId,
        [property: Id(1)] string Sha256,
        [property: Id(2)] string[] ScopedContracts,
        [property: Id(3)] string[] SubscribedSignals,
        [property: Id(4)] string[] PersonOnlyCalls,
        [property: Id(5)] bool IsValid,
        [property: Id(6)] string[] ValidationErrors);

    [GenerateSerializer, Alias("behavior.signal-cursor")]
    public sealed record BehaviorSignalCursor(
        [property: Id(0)] string SignalAlias,
        [property: Id(1)] long CursorPosition,
        [property: Id(2)] long StreamHead,
        [property: Id(3)] string? SourceFilter = null);

    [GenerateSerializer, Alias("behavior.script-manifest")]
    public sealed record BehaviorScriptManifest(
        [property: Id(0)] string ScriptId,
        [property: Id(1)] string Sha256,
        [property: Id(2)] string[] ScopedContracts,
        [property: Id(3)] string[] SubscribedSignals,
        [property: Id(4)] BehaviorMountStatus Status,
        [property: Id(5)] BehaviorSignalCursor[] Cursors,
        [property: Id(6)] string? ExperienceId = null,
        [property: Id(7)] DateTimeOffset? MountedAt = null,
        [property: Id(8)] string? LastError = null,
        [property: Id(9)] long ProcessedCount = 0,
        [property: Id(10)] string? CSharpSource = null);

    [GenerateSerializer, Alias("behavior.mount-result")]
    public sealed record BehaviorMountResult(
        [property: Id(0)] bool Succeeded,
        [property: Id(1)] BehaviorScriptManifest? Manifest,
        [property: Id(2)] string[] Errors);

    public interface IBehaviorGrantPort
    {
        Task GrantAsync(
            BrainId brainId,
            string scriptId,
            string[] scopedContracts,
            CancellationToken ct = default);

        Task RevokeAsync(
            BrainId brainId,
            string scriptId,
            CancellationToken ct = default);
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(BehaviorMountStatus))]
    [JsonSerializable(typeof(BehaviorCapabilities))]
    [JsonSerializable(typeof(BehaviorSignalCursor))]
    [JsonSerializable(typeof(BehaviorScriptManifest))]
    [JsonSerializable(typeof(BehaviorScriptManifest[]))]
    [JsonSerializable(typeof(BehaviorMountResult))]
    public sealed partial class BehaviorHostJsonContext : JsonSerializerContext;
}

namespace IntoChat.Sdk.Sandbox
{
    [NeuronAlias("workspace.skill"), DefaultNeuronType("workspace.skill")]
    public interface ISkill
    {
        [ReadOnly]
        [Description("Read the live C# behavior script source, Gherkin .feature BDD test, version, and mounted status of a skill (pass skill id as key, e.g. 'ino/ino-router' or 'greeting-responder').")]
        Task<SkillSnapshot> Read(CancellationToken ct = default);

        [AlwaysInterleave]
        [Description("Update or create a live C# reactive skill: compiles CSharpSource, runs optional Gherkin FeatureText in-memory on TestOS, and hot-mounts when verified and consented (or stages PendingRevision if new contract consent is needed).")]
        Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default);

        [AlwaysInterleave, PersonOnly]
        [Description("Owner-only: approve and hot-mount a staged pending skill revision.")]
        Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default);

        [AlwaysInterleave, PersonOnly]
        [Description("Owner-only: unmount this skill from ISoftwareHost.")]
        Task<bool> Unmount(CancellationToken ct = default);

        [AlwaysInterleave, PersonOnly]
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
}
