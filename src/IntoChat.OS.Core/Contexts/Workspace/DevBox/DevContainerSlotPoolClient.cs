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

/// <summary>
/// Transport abstraction for <c>agent-devcontainers-orchestrator</c> IPC:
/// AF_UNIX <c>orchestrator.sock</c> on Linux/macOS (and AF_UNIX-capable Windows) and
/// named-pipe / TCP / <c>docker exec -i</c> stdio bridge on Windows.
/// </summary>
internal interface IDevContainerOrchestratorTransport
{
    Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct);
}

internal interface IOrchestratorSlotOperations
{
    Task<OrchestratorSlotFsResponse> SlotFsAsync(OrchestratorSlotFsRequest request, CancellationToken ct);
    Task<OrchestratorAuthUnlockResponse> AuthUnlockAsync(string? key, string? project, string kind, string token, CancellationToken ct);
}

/// <summary>
/// Stores one-time <c>lease_token</c> secrets sealed via <see cref="ISecretSealer"/> (when available)
/// or pinned in non-swappable <see cref="PinnedSecretBuffer"/> memory, keyed by <c>(holder, slotId)</c>.
/// Never exposes plaintext tokens to LLM tool outputs or logs, and survives <c>roll-kernel</c> when
/// backed by sealed state under <c>IntoChatOS:Home</c>.
/// </summary>
internal sealed class LeaseTokenStore : IDisposable
{
    private readonly ISecretSealer? _sealer;
    private readonly string? _sealedStateDir;
    private readonly ConcurrentDictionary<(string Holder, string SlotId), Entry> _entries = new();

    private sealed record Entry(SealedSecret? Sealed, PinnedSecretBuffer? Pinned) : IDisposable
    {
        public void Dispose() => Pinned?.Dispose();
    }

    public LeaseTokenStore(ISecretSealer? sealer = null, string? sealedStateDir = null)
    {
        _sealer = sealer;
        _sealedStateDir = string.IsNullOrWhiteSpace(sealedStateDir) ? null : Path.GetFullPath(sealedStateDir);
    }

    public void Store(string holder, string slotId, string leaseToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseToken);

        var key = (holder, slotId);
        var bytes = Encoding.UTF8.GetBytes(leaseToken);
        try
        {
            SealedSecret? sealedSecret = _sealer?.Seal($"slot-lease:{holder}:{slotId}", leaseToken);
            PinnedSecretBuffer? pinned = sealedSecret is null ? new PinnedSecretBuffer(bytes) : null;

            if (_entries.TryRemove(key, out var previous))
            {
                previous.Dispose();
            }

            _entries[key] = new Entry(sealedSecret, pinned);
            if (sealedSecret is not null && _sealedStateDir is not null)
            {
                PersistSealedEntry(holder, slotId, sealedSecret);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public bool TryOpen(string holder, string slotId, out string leaseToken)
    {
        leaseToken = string.Empty;
        var key = (holder, slotId);
        if (!_entries.TryGetValue(key, out var entry))
        {
            if (_sealer is not null && _sealedStateDir is not null && TryLoadPersistedSealed(holder, slotId, out var loaded))
            {
                entry = new Entry(loaded, null);
                _entries[key] = entry;
            }
            else
            {
                return false;
            }
        }

        if (entry.Sealed is not null && _sealer is not null)
        {
            leaseToken = _sealer.Open(entry.Sealed);
            return !string.IsNullOrWhiteSpace(leaseToken);
        }

        if (entry.Pinned is not null && !entry.Pinned.IsZeroized)
        {
            leaseToken = entry.Pinned.UseSecret(static span => Encoding.UTF8.GetString(span));
            return !string.IsNullOrWhiteSpace(leaseToken);
        }

        return false;
    }

    public void Remove(string holder, string slotId)
    {
        if (_entries.TryRemove((holder, slotId), out var removed))
        {
            removed.Dispose();
        }

        if (_sealedStateDir is not null)
        {
            var path = SealedFilePath(holder, slotId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private void PersistSealedEntry(string holder, string slotId, SealedSecret secret)
    {
        Directory.CreateDirectory(_sealedStateDir!);
        var path = SealedFilePath(holder, slotId);
        var json = JsonSerializer.Serialize(secret, OrchestratorIpcJsonContext.Default.SealedSecret);
        File.WriteAllText(path, json);
    }

    private bool TryLoadPersistedSealed(string holder, string slotId, out SealedSecret secret)
    {
        secret = null!;
        var path = SealedFilePath(holder, slotId);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize(File.ReadAllText(path), OrchestratorIpcJsonContext.Default.SealedSecret);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.KeyId) || string.IsNullOrWhiteSpace(parsed.Cipher))
            {
                return false;
            }

            secret = parsed;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return false;
        }
    }

    private string SealedFilePath(string holder, string slotId)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{holder}\0{slotId}")));
        return Path.Combine(_sealedStateDir!, $"{digest}.sealed.json");
    }

    public void Dispose()
    {
        foreach (var kv in _entries.ToArray())
        {
            if (_entries.TryRemove(kv.Key, out var entry))
            {
                entry.Dispose();
            }
        }
    }
}

/// <summary>
/// Cross-platform <c>agent-devcontainers-orchestrator</c> IPC client implementing <see cref="ICompartmentSlotPool"/>.
/// Uses newline-delimited JSON over <c>orchestrator.sock</c> (<c>DEVCONTAINER_ORCHESTRATOR_SOCKET</c>) on Unix,
/// and supports named-pipe, TCP, or <c>docker exec -i</c> stdio bridges on Windows.
/// </summary>
internal sealed class DevContainerSlotPoolClient : ICompartmentSlotPool, IOrchestratorSlotOperations, IDisposable
{
    public const string DefaultSocketPath = "/run/devcontainer-orchestrator/orchestrator.sock";
    public const string SocketEnvVar = "DEVCONTAINER_ORCHESTRATOR_SOCKET";
    public const string DefaultWorkspacePath = "/workspaces/intochat";

    private readonly IDevContainerOrchestratorTransport _transport;
    private readonly LeaseTokenStore _leaseTokens;
    private readonly ILogger _logger;
    private long _seq;

    public DevContainerSlotPoolClient(
        IConfiguration? configuration = null,
        ISecretSealer? secretSealer = null,
        IProcessRunner? processRunner = null,
        IDevContainerOrchestratorTransport? transport = null,
        ILogger<DevContainerSlotPoolClient>? logger = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<DevContainerSlotPoolClient>.Instance;
        _transport = transport ?? CreateDefaultTransport(configuration, processRunner);
        var home = configuration?["IntoChatOS:Home"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Home");
        var sealedDir = string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, "state", "slot-leases");
        _leaseTokens = new LeaseTokenStore(secretSealer, sealedDir);
    }

    internal static IDevContainerOrchestratorTransport CreateDefaultTransport(
        IConfiguration? configuration,
        IProcessRunner? processRunner)
    {
        var pipeName = configuration?["IntoChatOS:DevContainers:NamedPipe"]
            ?? Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_PIPE");
        if (!string.IsNullOrWhiteSpace(pipeName))
        {
            return new NamedPipeOrchestratorTransport(pipeName);
        }

        var tcpEndpoint = configuration?["IntoChatOS:DevContainers:TcpBridge"]
            ?? Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_TCP");
        if (!string.IsNullOrWhiteSpace(tcpEndpoint))
        {
            return new TcpOrchestratorTransport(tcpEndpoint);
        }

        var socketPath = configuration?["IntoChatOS:DevContainers:SocketPath"]
            ?? configuration?[SocketEnvVar]
            ?? Environment.GetEnvironmentVariable(SocketEnvVar)
            ?? DefaultSocketPath;

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || File.Exists(socketPath))
        {
            return new UnixSocketOrchestratorTransport(socketPath);
        }

        var containerName = configuration?["IntoChatOS:DevContainers:OrchestratorContainer"]
            ?? Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_CONTAINER")
            ?? "devcontainer-orchestrator";
        return new DockerExecOrchestratorTransport(containerName, socketPath, processRunner ?? new SystemProcessRunner());
    }

    public async Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
    {
        JsonElement? req = string.IsNullOrWhiteSpace(projectFilter)
            ? null
            : SerializePayload(new OrchestratorStatusRequest(projectFilter.Trim()), OrchestratorIpcJsonContext.Default.OrchestratorStatusRequest);

        try
        {
            var resp = await CallCheckedAsync("operator_pool", req, ct).ConfigureAwait(false);
            if (resp.Payload is not { ValueKind: JsonValueKind.Object } payload)
            {
                return new CompartmentPoolSnapshot(true, false, 0, 0, null, 0, 0, 0, []);
            }

            var status = JsonSerializer.Deserialize(payload.GetRawText(), OrchestratorIpcJsonContext.Default.OrchestratorPoolStatus)
                ?? new OrchestratorPoolStatus("v1", false, 0, new OrchestratorRamTelemetry(0, 0, 0, 0), 0, []);

            var rawSlots = status.Slots ?? [];
            var slots = rawSlots.Select(s => new CompartmentSlotLease(
                SlotId: s.SlotId,
                ProjectKey: !string.IsNullOrWhiteSpace(s.ProjectKey) ? s.ProjectKey : s.ProjectLabel,
                Holder: s.Holder ?? string.Empty,
                State: ParseSlotState(s.State),
                WorkspacePath: DefaultWorkspacePath,
                MappedLoopbackPort: ExtractMappedPort(s.ForwardPorts),
                AllowedEgressHosts: s.AllowedHosts,
                AcquiredAt: s.CreatedAt)).ToArray();

            var active = slots.Count(static s => s.State == CompartmentSlotState.Active);
            var parked = slots.Count(static s => s.State == CompartmentSlotState.Parked);

            return new CompartmentPoolSnapshot(
                Connected: true,
                Paused: status.Paused,
                PoolRamLimitBytes: status.Ram.PoolLimitBytes,
                LiveRamUsedBytes: status.Ram.PoolUsedBytes,
                PoolCpuLimitCores: status.PoolCpuLimit > 0 ? status.PoolCpuLimit : null,
                ActiveSlots: active,
                ParkedSlots: parked,
                QueuedExecCount: status.ExecQueueDepth,
                Slots: slots);
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException)
        {
            _logger.LogDebug(ex, "Orchestrator pool snapshot unavailable.");
            return new CompartmentPoolSnapshot(false, false, 0, 0, null, 0, 0, 0, []);
        }
    }

    public async Task<CompartmentSlotLease> AcquireAsync(
        string holder,
        string projectSlugOrPath,
        string? branchName = null,
        IReadOnlyList<string>? extraAllowedHosts = null,
        CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectSlugOrPath);

        string? validatedBranch = null;
        if (!string.IsNullOrWhiteSpace(branchName))
        {
            validatedBranch = ValidateBranchName(branchName);
        }

        var payload = SerializePayload(
            new OrchestratorAcquireRequest(
                Project: projectSlugOrPath.Trim(),
                Holder: normalizedHolder,
                Ephemeral: IsEphemeralSlotHolder(normalizedHolder),
                AllowHosts: extraAllowedHosts is { Count: > 0 } ? [.. extraAllowedHosts] : null),
            OrchestratorIpcJsonContext.Default.OrchestratorAcquireRequest);

        var resp = await CallCheckedAsync("acquire", payload, ct).ConfigureAwait(false);
        var acq = DeserializePayload(resp, OrchestratorIpcJsonContext.Default.OrchestratorAcquireResponse, "acquire");

        if (!string.IsNullOrWhiteSpace(acq.LeaseToken))
        {
            _leaseTokens.Store(normalizedHolder, acq.SlotId, acq.LeaseToken);
        }

        if (validatedBranch is not null)
        {
            var checkout = await ExecAsync(normalizedHolder, acq.SlotId, ["git", "checkout", validatedBranch], null, ct).ConfigureAwait(false);
            if (!checkout.Ok)
            {
                var createBranch = await ExecAsync(normalizedHolder, acq.SlotId, ["git", "checkout", "-b", validatedBranch], null, ct).ConfigureAwait(false);
                if (!createBranch.Ok)
                {
                    throw new InvalidOperationException(
                        $"Slot '{acq.SlotId}' acquired, but git checkout '{validatedBranch}' failed: {RedactLeaseTokens(createBranch.Stderr, acq.LeaseToken)}");
                }
            }
        }

        return new CompartmentSlotLease(
            SlotId: acq.SlotId,
            ProjectKey: !string.IsNullOrWhiteSpace(acq.ProjectKey) ? acq.ProjectKey : acq.ProjectLabel,
            Holder: acq.Holder,
            State: ParseSlotState(acq.State),
            WorkspacePath: ResolveWorkspacePath(acq.WorkspacePaths),
            MappedLoopbackPort: ExtractMappedPort(acq.ForwardPorts),
            AllowedEgressHosts: acq.AllowedHosts,
            AcquiredAt: DateTimeOffset.UtcNow);
    }

    public Task<CompartmentExecResult> ExecAsync(
        string holder,
        string slotId,
        IReadOnlyList<string> command,
        string? workingDirectory = null,
        CancellationToken ct = default)
        => ExecAsync(holder, slotId, command, workingDirectory, environment: null, ct);

    public async Task<CompartmentExecResult> ExecAsync(
        string holder,
        string slotId,
        IReadOnlyList<string> command,
        string? workingDirectory,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ArgumentNullException.ThrowIfNull(command);
        if (command.Count == 0)
        {
            throw new ArgumentException("Exec command cannot be empty.", nameof(command));
        }

        if (!_leaseTokens.TryOpen(normalizedHolder, slotId.Trim(), out var leaseToken))
        {
            // Attempt automatic resume if slot was parked or kernel restarted with sealed/orchestrator state.
            var resumed = await ResumeAsync(normalizedHolder, slotId, ct).ConfigureAwait(false);
            _ = resumed;
            if (!_leaseTokens.TryOpen(normalizedHolder, slotId.Trim(), out leaseToken))
            {
                throw new InvalidOperationException($"No active lease token is available for holder '{normalizedHolder}' on slot '{slotId}'.");
            }
        }

        var sanitizedEnv = environment is { Count: > 0 }
            ? SlotProxyAuthBridge.BuildSanitizedSlotEnvironment(environment)
            : null;
        if (sanitizedEnv is { Count: 0 })
        {
            sanitizedEnv = null;
        }

        var payload = SerializePayload(
            new OrchestratorExecRequest(
                SlotId: slotId.Trim(),
                LeaseToken: leaseToken,
                Command: [.. command],
                Cwd: string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory.Trim(),
                Env: sanitizedEnv),
            OrchestratorIpcJsonContext.Default.OrchestratorExecRequest);

        var resp = await CallCheckedAsync("exec", payload, ct).ConfigureAwait(false);
        var exec = DeserializePayload(resp, OrchestratorIpcJsonContext.Default.OrchestratorExecResponse, "exec");

        return new CompartmentExecResult(
            Ok: exec.ExitCode == 0,
            ExitCode: exec.ExitCode,
            Stdout: RedactLeaseTokens(exec.Stdout, leaseToken),
            Stderr: RedactLeaseTokens(exec.Stderr, leaseToken));
    }

    public async Task<string> ReadReadOnlyMainFileAsync(
        string projectSlugOrPath,
        string relativePath,
        int? startLine = null,
        int? endLine = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectSlugOrPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var fsResp = await SlotFsAsync(
            new OrchestratorSlotFsRequest(
                Op: "read",
                Target: "@main",
                Project: projectSlugOrPath.Trim(),
                Path: relativePath.Trim(),
                StartLine: startLine,
                EndLine: endLine),
            ct).ConfigureAwait(false);

        return fsResp.Content ?? string.Empty;
    }

    public async Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);

        var payload = SerializePayload(
            new OrchestratorParkRequest(slotId.Trim(), normalizedHolder),
            OrchestratorIpcJsonContext.Default.OrchestratorParkRequest);

        var resp = await CallCheckedAsync("park", payload, ct).ConfigureAwait(false);
        var park = DeserializePayload(resp, OrchestratorIpcJsonContext.Default.OrchestratorParkResponse, "park");

        return new CompartmentSlotLease(
            SlotId: park.SlotId,
            ProjectKey: string.Empty,
            Holder: normalizedHolder,
            State: ParseSlotState(park.State),
            WorkspacePath: DefaultWorkspacePath);
    }

    public async Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);

        var payload = SerializePayload(
            new OrchestratorResumeRequest(Target: slotId.Trim(), Holder: normalizedHolder),
            OrchestratorIpcJsonContext.Default.OrchestratorResumeRequest);

        var resp = await CallCheckedAsync("resume", payload, ct).ConfigureAwait(false);
        var resumed = DeserializePayload(resp, OrchestratorIpcJsonContext.Default.OrchestratorResumeResponse, "resume");

        if (!string.IsNullOrWhiteSpace(resumed.LeaseToken))
        {
            _leaseTokens.Store(normalizedHolder, resumed.SlotId, resumed.LeaseToken);
        }

        return new CompartmentSlotLease(
            SlotId: resumed.SlotId,
            ProjectKey: !string.IsNullOrWhiteSpace(resumed.ProjectKey) ? resumed.ProjectKey : resumed.ProjectLabel,
            Holder: resumed.Holder,
            State: ParseSlotState(resumed.State),
            WorkspacePath: ResolveWorkspacePath(resumed.WorkspacePaths),
            MappedLoopbackPort: ExtractMappedPort(resumed.ForwardPorts),
            AllowedEgressHosts: resumed.AllowedHosts,
            AcquiredAt: DateTimeOffset.UtcNow);
    }

    public async Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);

        var payload = SerializePayload(
            new OrchestratorReleaseRequest(
                slotId.Trim(),
                normalizedHolder,
                Discard: IsEphemeralSlotHolder(normalizedHolder)),
            OrchestratorIpcJsonContext.Default.OrchestratorReleaseRequest);

        _ = await CallCheckedAsync("release", payload, ct).ConfigureAwait(false);
        _leaseTokens.Remove(normalizedHolder, slotId.Trim());
    }

    public async Task<OrchestratorSlotFsResponse> SlotFsAsync(OrchestratorSlotFsRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var payload = SerializePayload(request, OrchestratorIpcJsonContext.Default.OrchestratorSlotFsRequest);
        var resp = await CallCheckedAsync("fs", payload, ct).ConfigureAwait(false);
        return DeserializePayload(resp, OrchestratorIpcJsonContext.Default.OrchestratorSlotFsResponse, "fs");
    }

    public async Task<OrchestratorAuthUnlockResponse> AuthUnlockAsync(
        string? key,
        string? project,
        string kind,
        string token,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var normalizedKind = string.IsNullOrWhiteSpace(kind) ? "forge" : kind.Trim().ToLowerInvariant();
        var payload = SerializePayload(
            new OrchestratorAuthUnlockRequest(key?.Trim(), project?.Trim(), normalizedKind, token),
            OrchestratorIpcJsonContext.Default.OrchestratorAuthUnlockRequest);
        var resp = await CallCheckedAsync("auth_unlock", payload, ct).ConfigureAwait(false);
        return DeserializePayload(resp, OrchestratorIpcJsonContext.Default.OrchestratorAuthUnlockResponse, "auth_unlock");
    }

    internal bool HasStoredLeaseToken(string holder, string slotId)
        => _leaseTokens.TryOpen(NormalizeBrainHolder(holder), slotId.Trim(), out _);

    public void Dispose() => _leaseTokens.Dispose();

    internal static string NormalizeBrainHolder(string holder)
    {
        if (string.IsNullOrWhiteSpace(holder))
        {
            throw new ArgumentException("Holder is required and must obey '--holder-prefix brain/{brainId}'.", nameof(holder));
        }

        var trimmed = holder.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid holder '{holder}'.", nameof(holder));
        }

        if (!trimmed.StartsWith("brain/", StringComparison.Ordinal) || trimmed.Length <= "brain/".Length)
        {
            throw new ArgumentException(
                $"Holder '{holder}' violates brain isolation (--holder-prefix brain/{{brainId}}).",
                nameof(holder));
        }

        var brainSegment = trimmed["brain/".Length..].Split('/')[0];
        if (string.IsNullOrWhiteSpace(brainSegment))
        {
            throw new ArgumentException(
                $"Holder '{holder}' must include a non-empty brainId after 'brain/'.",
                nameof(holder));
        }

        return trimmed;
    }

    private static bool IsEphemeralSlotHolder(string normalizedHolder)
    {
        if (string.IsNullOrWhiteSpace(normalizedHolder))
        {
            return false;
        }

        foreach (var segment in normalizedHolder.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.StartsWith("gym-", StringComparison.OrdinalIgnoreCase)
                || segment.StartsWith("ephemeral-", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ValidateBranchName(string branchName)
    {
        var trimmed = branchName.Trim();
        if (trimmed.StartsWith('-')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid branch name '{branchName}'.", nameof(branchName));
        }

        return trimmed;
    }

    private async Task<OrchestratorIpcEnvelopeResponse> CallCheckedAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var resp = await _transport.CallAsync(method, payload, ct).ConfigureAwait(false);
        if (!resp.Ok)
        {
            var err = resp.Error;
            throw new OrchestratorIpcException(
                err?.Code ?? "ERR_INTERNAL",
                err?.Message ?? $"Orchestrator method '{method}' failed.",
                err?.Hint);
        }

        return resp;
    }

    private static JsonElement SerializePayload<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
        => JsonSerializer.SerializeToElement(value, typeInfo);

    private static T DeserializePayload<T>(
        OrchestratorIpcEnvelopeResponse resp,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        string method)
    {
        if (resp.Payload is not { ValueKind: JsonValueKind.Object } payload)
        {
            throw new InvalidOperationException($"Orchestrator method '{method}' returned an empty payload.");
        }

        return JsonSerializer.Deserialize(payload.GetRawText(), typeInfo)
            ?? throw new InvalidOperationException($"Failed to decode orchestrator '{method}' payload.");
    }

    internal static CompartmentSlotState ParseSlotState(string? raw)
        => (raw?.Trim().ToLowerInvariant()) switch
        {
            "creating" => CompartmentSlotState.Creating,
            "active" => CompartmentSlotState.Active,
            "parked" => CompartmentSlotState.Parked,
            "releasing" => CompartmentSlotState.Releasing,
            "evicting" => CompartmentSlotState.Evicting,
            "failed" => CompartmentSlotState.Failed,
            "removed" => CompartmentSlotState.Removed,
            _ => CompartmentSlotState.Failed,
        };

    private static string ResolveWorkspacePath(Dictionary<string, string>? workspacePaths)
    {
        if (workspacePaths is { Count: > 0 })
        {
            foreach (var val in workspacePaths.Values)
            {
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
        }

        return DefaultWorkspacePath;
    }

    private static int? ExtractMappedPort(Dictionary<string, string>? forwardPorts)
    {
        if (forwardPorts is null)
        {
            return null;
        }

        foreach (var raw in forwardPorts.Values)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var candidate = raw.Trim();
            var colon = candidate.LastIndexOf(':');
            if (colon >= 0)
            {
                candidate = candidate[(colon + 1)..];
            }

            if (int.TryParse(candidate, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port > 0)
            {
                return port;
            }
        }

        return null;
    }

    private static string RedactLeaseTokens(string text, string leaseToken)
        => string.IsNullOrEmpty(text) || string.IsNullOrEmpty(leaseToken)
            ? text
            : text.Replace(leaseToken, "[REDACTED]", StringComparison.Ordinal);

    internal string NextRequestId() => $"ic-{Interlocked.Increment(ref _seq)}";
}

/// <summary>Direct AF_UNIX newline-delimited JSON transport over <c>orchestrator.sock</c> with Caller Lifeline cancellation.</summary>
internal sealed class UnixSocketOrchestratorTransport(string socketPath) : IDevContainerOrchestratorTransport
{
    private long _seq;

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);

        using var cancelReg = ct.Register(static state =>
        {
            try { ((Socket)state!).Dispose(); } catch (ObjectDisposedException) { }
        }, socket);

        await using var stream = new NetworkStream(socket, ownsSocket: false);
        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Interlocked.Increment(ref _seq)}", payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await stream.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new EndOfStreamException($"Orchestrator socket '{socketPath}' closed before returning a response for '{method}'.");
        }

        return JsonSerializer.Deserialize(line, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new InvalidOperationException($"Orchestrator returned null envelope for '{method}'.");
    }
}

/// <summary>Named-pipe newline-delimited JSON bridge transport for Windows hosts.</summary>
internal sealed class NamedPipeOrchestratorTransport(string pipeName) : IDevContainerOrchestratorTransport
{
    private long _seq;

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var normalizedPipe = pipeName.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase)
            ? pipeName[@"\\.\pipe\".Length..]
            : pipeName;
        await using var pipe = new NamedPipeClientStream(".", normalizedPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, ct).ConfigureAwait(false);

        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Interlocked.Increment(ref _seq)}", payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        await pipe.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await pipe.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new EndOfStreamException($"Named pipe '{normalizedPipe}' closed before returning '{method}'.");
        }

        return JsonSerializer.Deserialize(line, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new InvalidOperationException($"Orchestrator returned null envelope for '{method}'.");
    }
}

/// <summary>TCP loopback newline-delimited JSON bridge transport for Windows/WSL2 forwarded orchestrator sockets.</summary>
internal sealed class TcpOrchestratorTransport(string hostAndPort) : IDevContainerOrchestratorTransport
{
    private long _seq;

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var trimmed = hostAndPort.Trim().Replace("tcp://", "", StringComparison.OrdinalIgnoreCase);
        var colon = trimmed.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(trimmed[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
        {
            throw new ArgumentException($"Invalid TCP orchestrator endpoint '{hostAndPort}'.");
        }

        var host = trimmed[..colon];
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, ct).ConfigureAwait(false);

        using var cancelReg = ct.Register(static state =>
        {
            try { ((TcpClient)state!).Dispose(); } catch (ObjectDisposedException) { }
        }, tcp);

        await using var stream = tcp.GetStream();
        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Interlocked.Increment(ref _seq)}", payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await stream.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new EndOfStreamException($"TCP bridge '{hostAndPort}' closed before returning '{method}'.");
        }

        return JsonSerializer.Deserialize(line, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new InvalidOperationException($"Orchestrator returned null envelope for '{method}'.");
    }
}

/// <summary>
/// Windows <c>docker exec -i</c> stdio bridge invoking <c>devcontainer-orchestrator</c> inside the running container
/// when an AF_UNIX host socket is not directly reachable.
/// </summary>
internal sealed class DockerExecOrchestratorTransport(
    string containerName,
    string socketPath,
    IProcessRunner processes) : IDevContainerOrchestratorTransport
{
    private const string StdioUnixSocketRelayScript =
        "if command -v socat >/dev/null 2>&1; then exec socat STDIO UNIX-CONNECT:\"$1\"; " +
        "elif command -v nc >/dev/null 2>&1; then exec nc -U \"$1\"; " +
        "elif command -v node >/dev/null 2>&1; then ORCH_SOCK=\"$1\" exec node -e \"const fs=require('fs'),net=require('net');const req=fs.readFileSync(0,'utf8');const s=net.connect(process.env.ORCH_SOCK,()=>s.write(req));let b='';s.setEncoding('utf8');s.on('data',c=>{b+=c;const i=b.indexOf('\\n');if(i>=0){process.stdout.write(b.slice(0,i+1),()=>process.exit(0));}});s.on('end',()=>{if(b)process.stdout.write(b);process.exit(0);});s.on('error',e=>{console.error(e.message);process.exit(1);});\"; " +
        "elif command -v python3 >/dev/null 2>&1; then exec python3 -c \"import socket,sys; s=socket.socket(socket.AF_UNIX,socket.SOCK_STREAM); s.connect(sys.argv[1]); s.sendall(sys.stdin.buffer.read()); s.shutdown(socket.SHUT_WR); print(s.makefile('rb').readline().decode(), end='')\" \"$1\"; " +
        "else echo 'No stdio UNIX socket relay (socat, nc, node, python3) found in container.' >&2; exit 127; fi";

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var args = BuildCliArguments(method, payload, out var stdinData);
        var dockerArgs = args.Count > 0 && string.Equals(args[0], "sh", StringComparison.Ordinal)
            ? new List<string> { "exec", "-i", containerName }
            : new List<string> { "exec", "-i", containerName, "devcontainer-orchestrator" };
        dockerArgs.AddRange(args);

        if (stdinData is null)
        {
            var result = await processes.RunAsync("docker", [.. dockerArgs], Directory.GetCurrentDirectory(), null, ct).ConfigureAwait(false);
            return ParseCliResponse(method, result.ExitCode, result.Output, result.Error);
        }

        var psi = new ProcessStartInfo("docker")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var key in psi.Environment.Keys.Where(SlotProxyAuthBridge.IsSecretEnvVariable).ToArray())
        {
            psi.Environment.Remove(key);
        }
        foreach (var a in dockerArgs)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start 'docker exec -i' process for devcontainer-orchestrator.");
        await proc.StandardInput.WriteAsync(stdinData.AsMemory(), ct).ConfigureAwait(false);
        proc.StandardInput.Close();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return ParseCliResponse(method, proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    internal List<string> BuildCliArguments(string method, JsonElement? payload, out string? stdinData)
    {
        stdinData = null;
        var args = new List<string>();
        switch (method)
        {
            case "operator_pool":
                args.AddRange(["operator", "pool", "--socket", socketPath, "--json"]);
                if (GetString(payload, "project") is { } projFilter)
                {
                    args.AddRange(["--project", projFilter]);
                }
                break;

            case "acquire":
                args.AddRange(["acquire", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                if (GetString(payload, "project") is { } acqProj) { args.AddRange(["--project", acqProj]); }
                if (GetBool(payload, "ephemeral")) { args.Add("--ephemeral"); }
                if (payload?.TryGetProperty("allow_hosts", out var ah) == true && ah.ValueKind == JsonValueKind.Array)
                {
                    foreach (var host in ah.EnumerateArray())
                    {
                        if (host.GetString() is { Length: > 0 } h) { args.AddRange(["--allow-host", h]); }
                    }
                }
                break;

            case "exec":
                // Pass lease_token (and full exec payload) strictly via NDJSON over stdin to orchestrator.sock,
                // never placing lease_token on docker exec or container CLI argv.
                args.AddRange(["sh", "-c", StdioUnixSocketRelayScript, "sh", socketPath]);
                stdinData = JsonSerializer.Serialize(
                    new OrchestratorIpcEnvelopeRequest("exec", Guid.NewGuid().ToString("N"), payload),
                    OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest) + "\n";
                break;

            case "fs":
                var op = GetString(payload, "op") ?? "read";
                var target = GetString(payload, "target") ?? "@main";
                args.AddRange(["fs", op, target, "--socket", socketPath, "--stdin-json", "--json"]);
                if (GetString(payload, "project") is { } fsProj) { args.AddRange(["--project", fsProj]); }
                stdinData = payload?.GetRawText() ?? "{}";
                break;

            case "park":
                args.AddRange(["park", GetString(payload, "slot_id") ?? "", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                break;

            case "resume":
                args.AddRange(["resume", GetString(payload, "target") ?? "", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                break;

            case "release":
                args.AddRange(["release", GetString(payload, "slot_id") ?? "", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                if (GetBool(payload, "discard")) { args.Add("--discard"); }
                break;

            case "auth_unlock":
                args.AddRange(["auth-unlock", "--socket", socketPath, "--kind", GetString(payload, "kind") ?? "forge", "--json"]);
                if (GetString(payload, "key") is { } key) { args.AddRange(["--key", key]); }
                else if (GetString(payload, "project") is { } authProj) { args.AddRange(["--project", authProj]); }
                stdinData = (GetString(payload, "token") ?? "") + "\n";
                break;

            default:
                throw new NotSupportedException($"CLI bridge does not support method '{method}'.");
        }

        return args;
    }

    private static OrchestratorIpcEnvelopeResponse ParseCliResponse(string method, int exitCode, string stdout, string stderr)
    {
        if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ok", out _))
            {
                return JsonSerializer.Deserialize(stdout, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
                    ?? new OrchestratorIpcEnvelopeResponse(false, null, new OrchestratorIpcError("ERR_DECODE", "Empty NDJSON response."), null);
            }

            return new OrchestratorIpcEnvelopeResponse(true, null, null, doc.RootElement.Clone());
        }

        // For exec, non-zero exit code may still emit structured ExecResponse JSON on stdout.
        if (method == "exec" && !string.IsNullOrWhiteSpace(stdout))
        {
            try
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.TryGetProperty("exit_code", out _))
                {
                    return new OrchestratorIpcEnvelopeResponse(true, null, null, doc.RootElement.Clone());
                }
            }
            catch (JsonException)
            {
            }
        }

        var msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        return new OrchestratorIpcEnvelopeResponse(
            Ok: false,
            RequestId: null,
            Error: new OrchestratorIpcError("ERR_INTERNAL", msg.Trim()),
            Payload: null);
    }

    private static string? GetString(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static bool GetBool(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } obj
            && obj.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.True;
}
