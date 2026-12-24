using System.Text.Json.Serialization;

namespace IntoChat.CiRunners;

internal sealed record CiRunnerPauseWireRequest([property: JsonPropertyName("reason")] string Reason);

internal sealed record CiRunnerDoctorFallbackWire(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("exit_code")] int ExitCode,
    [property: JsonPropertyName("detail")] string Detail);

internal sealed record CiRunnerStatusWire(
    [property: JsonPropertyName("schema_version")] int SchemaVersion = 2,
    [property: JsonPropertyName("paused")] bool Paused = false,
    [property: JsonPropertyName("token_unlocked")] bool TokenUnlocked = false,
    [property: JsonPropertyName("isolation_backend")] string? IsolationBackend = null,
    [property: JsonPropertyName("cache_bytes")] long CacheBytes = 0,
    [property: JsonPropertyName("memory_available_mib")] long MemoryAvailableMiB = 0,
    [property: JsonPropertyName("load_average_1m")] double LoadAverage1m = 0.0,
    [property: JsonPropertyName("repositories")] string[]? Repositories = null,
    [property: JsonPropertyName("tiers")] CiRunnerTierWire[]? Tiers = null,
    [property: JsonPropertyName("pods")] CiRunnerPodWire[]? Pods = null,
    [property: JsonPropertyName("last_error")] string? LastError = null);

internal sealed record CiRunnerTierWire(
    [property: JsonPropertyName("tier")] string? Tier = null,
    [property: JsonPropertyName("configured_slots")] int ConfiguredSlots = 0,
    [property: JsonPropertyName("active_pods")] int ActivePods = 0,
    [property: JsonPropertyName("queued_jobs")] int QueuedJobs = 0,
    [property: JsonPropertyName("memory_limit_mib")] int MemoryLimitMiB = 0);

internal sealed record CiRunnerPodWire(
    [property: JsonPropertyName("pod_id")] string? PodId = null,
    [property: JsonPropertyName("tier")] string? Tier = null,
    [property: JsonPropertyName("state")] string? State = null,
    [property: JsonPropertyName("repository")] string? Repository = null,
    [property: JsonPropertyName("workflow_job_name")] string? WorkflowJobName = null,
    [property: JsonPropertyName("run_id")] long? RunId = null,
    [property: JsonPropertyName("started_at_utc")] DateTimeOffset? StartedAtUtc = null,
    [property: JsonPropertyName("inner_docker_active")] bool InnerDockerActive = false);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(CiRunnerPauseWireRequest))]
[JsonSerializable(typeof(CiRunnerDoctorFallbackWire))]
[JsonSerializable(typeof(CiRunnerStatusWire))]
[JsonSerializable(typeof(CiRunnerTierWire))]
[JsonSerializable(typeof(CiRunnerTierWire[]))]
[JsonSerializable(typeof(CiRunnerPodWire))]
[JsonSerializable(typeof(CiRunnerPodWire[]))]
internal sealed partial class CiRunnerWireJsonContext : JsonSerializerContext;
