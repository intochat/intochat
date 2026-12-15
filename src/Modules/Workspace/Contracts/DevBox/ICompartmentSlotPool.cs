using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.OS.Modules.Apps.DevBox;

[JsonConverter(typeof(JsonStringEnumConverter<CompartmentSlotState>))]
[GenerateSerializer, Alias("devbox.compartment-slot-state")]
public enum CompartmentSlotState
{
    [JsonStringEnumMemberName("creating")] Creating = 0,
    [JsonStringEnumMemberName("active")] Active = 1,
    [JsonStringEnumMemberName("parked")] Parked = 2,
    [JsonStringEnumMemberName("releasing")] Releasing = 3,
    [JsonStringEnumMemberName("evicting")] Evicting = 4,
    [JsonStringEnumMemberName("failed")] Failed = 5,
    [JsonStringEnumMemberName("removed")] Removed = 6,
}

/// <summary>
/// Redacted lease view for an <c>agent-devcontainers-orchestrator</c> compartment slot.
/// Never carries the raw <c>lease_token</c>, keeping session tokens invisible to LLM prompts and logs.
/// </summary>
[GenerateSerializer, Alias("devbox.compartment-slot-lease")]
public sealed record CompartmentSlotLease(
    [property: Id(0)] string SlotId,
    [property: Id(1)] string ProjectKey,
    [property: Id(2)] string Holder,
    [property: Id(3)] CompartmentSlotState State,
    [property: Id(4)] string WorkspacePath,
    [property: Id(5)] int? MappedLoopbackPort = null,
    [property: Id(6)] string[]? AllowedEgressHosts = null,
    [property: Id(7)] DateTimeOffset AcquiredAt = default);

[GenerateSerializer, Alias("devbox.compartment-exec-result")]
public sealed record CompartmentExecResult(
    [property: Id(0)] bool Ok,
    [property: Id(1)] int ExitCode,
    [property: Id(2)] string Stdout,
    [property: Id(3)] string Stderr,
    [property: Id(4)] bool QueuedByRamScheduler = false);

[GenerateSerializer, Alias("devbox.compartment-pool-snapshot")]
public sealed record CompartmentPoolSnapshot(
    [property: Id(0)] bool Connected,
    [property: Id(1)] bool Paused,
    [property: Id(2)] long PoolRamLimitBytes,
    [property: Id(3)] long LiveRamUsedBytes,
    [property: Id(4)] double? PoolCpuLimitCores,
    [property: Id(5)] int ActiveSlots,
    [property: Id(6)] int ParkedSlots,
    [property: Id(7)] int QueuedExecCount,
    [property: Id(8)] CompartmentSlotLease[] Slots);

/// <summary>
/// Domain port for IntoChat OS Userland Compartment &amp; Devcontainer Orchestration (<c>orchestrator.sock</c>).
/// Enforces <c>--holder-prefix brain/{brainId}</c> isolation, read-only <c>@main</c> inspection, and hidden lease tokens.
/// </summary>
public interface ICompartmentSlotPool
{
    Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default);

    Task<CompartmentSlotLease> AcquireAsync(
        string holder,
        string projectSlugOrPath,
        string? branchName = null,
        IReadOnlyList<string>? extraAllowedHosts = null,
        CancellationToken ct = default);

    Task<CompartmentExecResult> ExecAsync(
        string holder,
        string slotId,
        IReadOnlyList<string> command,
        string? workingDirectory = null,
        CancellationToken ct = default);

    Task<string> ReadReadOnlyMainFileAsync(
        string projectSlugOrPath,
        string relativePath,
        int? startLine = null,
        int? endLine = null,
        CancellationToken ct = default);

    Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default);

    Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default);

    Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default);
}
