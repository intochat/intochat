using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat;
using IntoChat.Contracts;

namespace IntoChat.CiRunners;

[JsonConverter(typeof(JsonStringEnumConverter<CiRunnerSlotTier>))]
public enum CiRunnerSlotTier
{
    Little = 0,
    Big = 1,
    Mega = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter<CiRunnerPodState>))]
public enum CiRunnerPodState
{
    Idle = 0,
    Booting = 1,
    RunningJob = 2,
    Draining = 3,
    Paused = 4,
    Faulted = 5,
}

[GenerateSerializer, Alias("ci-runners.slot-budget")]
public sealed record CiRunnerTierBudget(
    [property: Id(0), JsonConverter(typeof(JsonStringEnumConverter<CiRunnerSlotTier>))] CiRunnerSlotTier Tier,
    [property: Id(1)] int ConfiguredSlots,
    [property: Id(2)] int ActivePods,
    [property: Id(3)] int QueuedJobs,
    [property: Id(4)] int MemoryLimitMiB);

[GenerateSerializer, Alias("ci-runners.pod")]
public sealed record CiRunnerPodStatus(
    [property: Id(0)] string PodId,
    [property: Id(1), JsonConverter(typeof(JsonStringEnumConverter<CiRunnerSlotTier>))] CiRunnerSlotTier Tier,
    [property: Id(2), JsonConverter(typeof(JsonStringEnumConverter<CiRunnerPodState>))] CiRunnerPodState State,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Repository = null,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WorkflowJobName = null,
    [property: Id(5)] long? RunId = null,
    [property: Id(6)] DateTimeOffset? StartedAtUtc = null,
    [property: Id(7)] bool InnerDockerActive = false);

[GenerateSerializer, Alias("ci-runners.snapshot")]
public sealed record CiRunnerPoolSnapshot(
    [property: Id(0)] int SchemaVersion,
    [property: Id(1)] bool DaemonReachable,
    [property: Id(2)] bool Paused,
    [property: Id(3)] bool TokenUnlockedInRam,
    [property: Id(4)] string IsolationBackend,
    [property: Id(5)] long CacheBytes,
    [property: Id(6)] long MemoryAvailableMiB,
    [property: Id(7)] double LoadAverage1m,
    [property: Id(8)] string[] MonitoredRepositories,
    [property: Id(9)] CiRunnerTierBudget[] Tiers,
    [property: Id(10)] CiRunnerPodStatus[] Pods,
    [property: Id(11), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LastError = null);

[Signal("ci-runners.job-started")]
public sealed record CiJobStarted(string PodId, string Repository, string JobName, CiRunnerSlotTier Tier) : Signal;

[Signal("ci-runners.job-completed")]
public sealed record CiJobCompleted(string PodId, string Repository, string JobName, bool Succeeded, int DurationSeconds) : Signal;

[Signal("ci-runners.pool-state-changed")]
public sealed record CiRunnerPoolStateChanged(bool Paused, string Reason) : Signal;

[NeuronAlias("ci-runners"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Ephemeral self-hosted GitHub Actions CI runner pool (little/big/mega micro-VM or Sysbox pods) sharing the single on-demand Moby/Kata OCI engine and unlocked via Rust pin-vault4.")]
public interface ICiRunnerPool
{
    const string ModuleId = "ci-runners";
    const string DefaultKey = "pool";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<CiRunnerPoolSnapshot> Status(CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<string> DoctorJson(CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<string> ReadJobLogs(string podOrJobId, int tailLines = 200, CancellationToken ct = default);

    Task<CiRunnerPoolSnapshot> ConfigureRepositories(string[] repositories, CancellationToken ct = default);

    Task<CiRunnerPoolSnapshot> Pause(string? reason = null, CancellationToken ct = default);

    Task<CiRunnerPoolSnapshot> Resume(CancellationToken ct = default);

    Task<bool> TriggerGuiUnlock(CancellationToken ct = default);
}
