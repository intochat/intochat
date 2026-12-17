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
