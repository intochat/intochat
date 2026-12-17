using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record OrchestratorIpcError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("file")] string? File = null,
    [property: JsonPropertyName("line")] int? Line = null,
    [property: JsonPropertyName("key")] string? Key = null,
    [property: JsonPropertyName("hint")] string? Hint = null,
    [property: JsonPropertyName("retryable")] bool? Retryable = null);

internal sealed record OrchestratorIpcEnvelopeRequest(
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("request_id")] string RequestId,
    [property: JsonPropertyName("payload")] JsonElement? Payload);

internal sealed record OrchestratorIpcEnvelopeResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("request_id")] string? RequestId,
    [property: JsonPropertyName("error")] OrchestratorIpcError? Error,
    [property: JsonPropertyName("payload")] JsonElement? Payload);

internal sealed record OrchestratorAcquireRequest(
    [property: JsonPropertyName("project")] string? Project,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("session_id")] string? SessionId = null,
    [property: JsonPropertyName("slot_id")] string? SlotId = null,
    [property: JsonPropertyName("ephemeral")] bool Ephemeral = false,
    [property: JsonPropertyName("wait")] bool Wait = false,
    [property: JsonPropertyName("timeout_sec")] long TimeoutSec = 0,
    [property: JsonPropertyName("allow_hosts")] string[]? AllowHosts = null);

internal sealed record OrchestratorAcquireResponse(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("lease_token")] string LeaseToken,
    [property: JsonPropertyName("project_key")] string ProjectKey,
    [property: JsonPropertyName("project_label")] string ProjectLabel,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("ephemeral")] bool Ephemeral,
    [property: JsonPropertyName("reused")] bool Reused,
    [property: JsonPropertyName("forward_ports")] Dictionary<string, string>? ForwardPorts = null,
    [property: JsonPropertyName("allowed_hosts")] string[]? AllowedHosts = null,
    [property: JsonPropertyName("workspace_paths")] Dictionary<string, string>? WorkspacePaths = null);

internal sealed record OrchestratorResumeResponse(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("lease_token")] string LeaseToken,
    [property: JsonPropertyName("project_key")] string ProjectKey,
    [property: JsonPropertyName("project_label")] string ProjectLabel,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("ephemeral")] bool Ephemeral,
    [property: JsonPropertyName("reused")] bool Reused,
    [property: JsonPropertyName("forward_ports")] Dictionary<string, string>? ForwardPorts = null,
    [property: JsonPropertyName("allowed_hosts")] string[]? AllowedHosts = null,
    [property: JsonPropertyName("workspace_paths")] Dictionary<string, string>? WorkspacePaths = null,
    [property: JsonPropertyName("restored_from")] string? RestoredFrom = null);

internal sealed record OrchestratorParkRequest(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("reason")] string? Reason = null);

internal sealed record OrchestratorParkResponse(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("state")] string State);

internal sealed record OrchestratorResumeRequest(
    [property: JsonPropertyName("target")] string Target,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("project")] string? Project = null,
    [property: JsonPropertyName("session_id")] string? SessionId = null,
    [property: JsonPropertyName("allow_hosts")] string[]? AllowHosts = null);

internal sealed record OrchestratorReleaseRequest(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("holder")] string Holder,
    [property: JsonPropertyName("discard")] bool Discard = false);

internal sealed record OrchestratorReleaseResponse(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("released")] bool Released);

internal sealed record OrchestratorExecRequest(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("lease_token")] string LeaseToken,
    [property: JsonPropertyName("command")] string[] Command,
    [property: JsonPropertyName("cwd")] string? Cwd = null,
    [property: JsonPropertyName("timeout_sec")] long TimeoutSec = 0,
    [property: JsonPropertyName("env")] Dictionary<string, string>? Env = null);

internal sealed record OrchestratorExecResponse(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("exit_code")] int ExitCode,
    [property: JsonPropertyName("stdout")] string Stdout,
    [property: JsonPropertyName("stderr")] string Stderr,
    [property: JsonPropertyName("duration_ms")] long DurationMs);

internal sealed record OrchestratorSlotFsRequest(
    [property: JsonPropertyName("op")] string Op,
    [property: JsonPropertyName("target")] string Target,
    [property: JsonPropertyName("project")] string? Project = null,
    [property: JsonPropertyName("path")] string? Path = null,
    [property: JsonPropertyName("subdir")] string? Subdir = null,
    [property: JsonPropertyName("pattern")] string? Pattern = null,
    [property: JsonPropertyName("start_line")] int? StartLine = null,
    [property: JsonPropertyName("end_line")] int? EndLine = null,
    [property: JsonPropertyName("content")] string? Content = null);

internal sealed record OrchestratorSlotFsResponse(
    [property: JsonPropertyName("target")] string Target,
    [property: JsonPropertyName("path")] string? Path = null,
    [property: JsonPropertyName("content")] string? Content = null,
    [property: JsonPropertyName("sha256")] string? Sha256 = null,
    [property: JsonPropertyName("matches")] string[]? Matches = null,
    [property: JsonPropertyName("diff")] string? Diff = null,
    [property: JsonPropertyName("size_bytes")] long SizeBytes = 0,
    [property: JsonPropertyName("truncated")] bool Truncated = false);

internal sealed record OrchestratorAuthUnlockRequest(
    [property: JsonPropertyName("key")] string? Key,
    [property: JsonPropertyName("project")] string? Project,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("token")] string Token);

internal sealed record OrchestratorAuthUnlockResponse(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("project_key")] string? ProjectKey = null,
    [property: JsonPropertyName("project_label")] string? ProjectLabel = null);

internal sealed record OrchestratorStatusRequest(
    [property: JsonPropertyName("project")] string? Project = null);

internal sealed record OrchestratorRamTelemetry(
    [property: JsonPropertyName("pool_limit_bytes")] long PoolLimitBytes,
    [property: JsonPropertyName("pool_used_bytes")] long PoolUsedBytes,
    [property: JsonPropertyName("memory_high_bytes")] long MemoryHighBytes,
    [property: JsonPropertyName("admitted_peak_bytes")] long AdmittedPeakBytes);

internal sealed record OrchestratorSlotTelemetry(
    [property: JsonPropertyName("slot_id")] string SlotId,
    [property: JsonPropertyName("project_key")] string ProjectKey,
    [property: JsonPropertyName("project_label")] string ProjectLabel,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("holder")] string? Holder = null,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt = default,
    [property: JsonPropertyName("forward_ports")] Dictionary<string, string>? ForwardPorts = null,
    [property: JsonPropertyName("allowed_hosts")] string[]? AllowedHosts = null);

internal sealed record OrchestratorPoolStatus(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("paused")] bool Paused,
    [property: JsonPropertyName("pool_cpu_limit")] double PoolCpuLimit,
    [property: JsonPropertyName("ram")] OrchestratorRamTelemetry Ram,
    [property: JsonPropertyName("exec_queue_depth")] int ExecQueueDepth,
    [property: JsonPropertyName("slots")] OrchestratorSlotTelemetry[]? Slots = null);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OrchestratorIpcEnvelopeRequest))]
[JsonSerializable(typeof(OrchestratorIpcEnvelopeResponse))]
[JsonSerializable(typeof(OrchestratorAcquireRequest))]
[JsonSerializable(typeof(OrchestratorAcquireResponse))]
[JsonSerializable(typeof(OrchestratorResumeRequest))]
[JsonSerializable(typeof(OrchestratorResumeResponse))]
[JsonSerializable(typeof(OrchestratorParkRequest))]
[JsonSerializable(typeof(OrchestratorParkResponse))]
[JsonSerializable(typeof(OrchestratorReleaseRequest))]
[JsonSerializable(typeof(OrchestratorReleaseResponse))]
[JsonSerializable(typeof(OrchestratorExecRequest))]
[JsonSerializable(typeof(OrchestratorExecResponse))]
[JsonSerializable(typeof(OrchestratorSlotFsRequest))]
[JsonSerializable(typeof(OrchestratorSlotFsResponse))]
[JsonSerializable(typeof(OrchestratorAuthUnlockRequest))]
[JsonSerializable(typeof(OrchestratorAuthUnlockResponse))]
[JsonSerializable(typeof(OrchestratorStatusRequest))]
[JsonSerializable(typeof(OrchestratorPoolStatus))]
[JsonSerializable(typeof(SealedSecret))]
internal sealed partial class OrchestratorIpcJsonContext : JsonSerializerContext;

internal sealed class OrchestratorIpcException(string code, string message, string? hint = null)
    : InvalidOperationException($"{code}: {message}" + (string.IsNullOrWhiteSpace(hint) ? "" : $" ({hint})"))
{
    public string Code { get; } = code;
    public string? Hint { get; } = hint;
}

internal interface IDevContainerOrchestratorTransport
{
    Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct);
}

internal interface IOrchestratorSlotOperations
{
    Task<OrchestratorSlotFsResponse> SlotFsAsync(OrchestratorSlotFsRequest request, CancellationToken ct);
    Task<OrchestratorAuthUnlockResponse> AuthUnlockAsync(string? key, string? project, string kind, string token, CancellationToken ct);
}
