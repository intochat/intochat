using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using IntoChat.Boot.Contracts;
using IntoChat.Capabilities.Connections.Sealing;
using IntoChat.Host.Execution;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Workspace.DevBox;

internal sealed class DevContainerSlotPoolClient : ICompartmentSlotPool, IOrchestratorSlotOperations, IDisposable
{
    public const string DefaultSocketPath = "/run/devcontainer-orchestrator/orchestrator.sock";
    public const string SocketEnvVar = "DEVCONTAINER_ORCHESTRATOR_SOCKET";
    public const string DefaultWorkspacePath = "/workspaces/intochat";

    private readonly IDevContainerOrchestratorTransport _transport;
    private readonly LeaseTokenStore _leaseTokens;
    private readonly ILogger? _logger;
    private long _seq;

    public DevContainerSlotPoolClient(
        IConfiguration? configuration = null,
        ISecretSealer? secretSealer = null,
        IProcessRunner? processRunner = null,
        IDevContainerOrchestratorTransport? transport = null,
        ILogger<DevContainerSlotPoolClient>? logger = null)
    {
        _logger = logger;
        _transport = transport ?? CreateDefaultTransport(configuration, processRunner);
        var home = configuration?["IntoChatOS:Home"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Home");
        var sealedDir = string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, "state", "slot-leases");
        _leaseTokens = new LeaseTokenStore(secretSealer, sealedDir);
    }

    internal static IDevContainerOrchestratorTransport CreateDefaultTransport(IConfiguration? configuration, IProcessRunner? processRunner)
    {
        var pipeName = configuration?["IntoChatOS:DevContainers:NamedPipe"] ?? Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_PIPE");
        if (!string.IsNullOrWhiteSpace(pipeName)) { return new NamedPipeOrchestratorTransport(pipeName); }
        var tcpEndpoint = configuration?["IntoChatOS:DevContainers:TcpBridge"] ?? Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_TCP");
        if (!string.IsNullOrWhiteSpace(tcpEndpoint)) { return new TcpOrchestratorTransport(tcpEndpoint); }
        var socketPath = configuration?["IntoChatOS:DevContainers:SocketPath"] ?? configuration?[SocketEnvVar] ?? Environment.GetEnvironmentVariable(SocketEnvVar) ?? DefaultSocketPath;
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || File.Exists(socketPath)) { return new UnixSocketOrchestratorTransport(socketPath); }
        var containerName = configuration?["IntoChatOS:DevContainers:OrchestratorContainer"] ?? Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_CONTAINER") ?? "devcontainer-orchestrator";
        return new DockerExecOrchestratorTransport(containerName, socketPath, processRunner ?? new SystemProcessRunner());
    }

    public async Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
    {
        JsonElement? req = string.IsNullOrWhiteSpace(projectFilter)
            ? null : DevContainerSlotPoolHelpers.SerializePayload(new OrchestratorStatusRequest(projectFilter.Trim()), DevContainersJsonContext.Default.OrchestratorStatusRequest);
        try
        {
            var resp = await CallCheckedAsync("operator_pool", req, ct).ConfigureAwait(false);
            return MapPoolSnapshot(resp);
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException)
        {
            _logger?.LogDebug(ex, "Orchestrator pool snapshot unavailable.");
            return new CompartmentPoolSnapshot(false, false, 0, 0, null, 0, 0, 0, []);
        }
    }

    private static CompartmentPoolSnapshot MapPoolSnapshot(OrchestratorIpcEnvelopeResponse resp)
    {
        if (resp.Payload is not { ValueKind: JsonValueKind.Object } payload) { return new CompartmentPoolSnapshot(true, false, 0, 0, null, 0, 0, 0, []); }
        var status = JsonSerializer.Deserialize(payload.GetRawText(), DevContainersJsonContext.Default.OrchestratorPoolStatus)
            ?? new OrchestratorPoolStatus("v1", false, 0, new OrchestratorRamTelemetry(0, 0, 0, 0), 0, []);
        var slots = (status.Slots ?? []).Select(static s => new CompartmentSlotLease(
            s.SlotId, !string.IsNullOrWhiteSpace(s.ProjectKey) ? s.ProjectKey : s.ProjectLabel, s.Holder ?? string.Empty,
            DevContainerSlotPoolHelpers.ParseSlotState(s.State), DefaultWorkspacePath,
            DevContainerSlotPoolHelpers.ExtractMappedPort(s.ForwardPorts), s.AllowedHosts, s.CreatedAt)).ToArray();
        return new CompartmentPoolSnapshot(true, status.Paused, status.Ram.PoolLimitBytes, status.Ram.PoolUsedBytes,
            status.PoolCpuLimit > 0 ? status.PoolCpuLimit : null,
            slots.Count(static s => s.State == CompartmentSlotState.Active), slots.Count(static s => s.State == CompartmentSlotState.Parked),
            status.ExecQueueDepth, slots);
    }

    public async Task<CompartmentSlotLease> AcquireAsync(
        string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectSlugOrPath);
        var validatedBranch = string.IsNullOrWhiteSpace(branchName) ? null : DevContainerSlotPoolHelpers.ValidateBranchName(branchName);
        var payload = DevContainerSlotPoolHelpers.SerializePayload(
            new OrchestratorAcquireRequest(projectSlugOrPath.Trim(), normalizedHolder, Ephemeral: DevContainerSlotPoolHelpers.IsEphemeralSlotHolder(normalizedHolder),
                AllowHosts: extraAllowedHosts is { Count: > 0 } ? [.. extraAllowedHosts] : null),
            DevContainersJsonContext.Default.OrchestratorAcquireRequest);
        var acq = DevContainerSlotPoolHelpers.DeserializePayload(await CallCheckedAsync("acquire", payload, ct).ConfigureAwait(false), DevContainersJsonContext.Default.OrchestratorAcquireResponse, "acquire");
        if (!string.IsNullOrWhiteSpace(acq.LeaseToken)) { _leaseTokens.Store(normalizedHolder, acq.SlotId, acq.LeaseToken); }
        if (validatedBranch is not null) { await CheckoutSlotBranchAsync(normalizedHolder, acq.SlotId, validatedBranch, acq.LeaseToken, ct).ConfigureAwait(false); }
        return new CompartmentSlotLease(acq.SlotId, !string.IsNullOrWhiteSpace(acq.ProjectKey) ? acq.ProjectKey : acq.ProjectLabel, acq.Holder,
            DevContainerSlotPoolHelpers.ParseSlotState(acq.State), DevContainerSlotPoolHelpers.ResolveWorkspacePath(acq.WorkspacePaths),
            DevContainerSlotPoolHelpers.ExtractMappedPort(acq.ForwardPorts), acq.AllowedHosts, DateTimeOffset.UtcNow);
    }

    private async Task CheckoutSlotBranchAsync(string holder, string slotId, string branch, string leaseToken, CancellationToken ct)
    {
        var checkout = await ExecAsync(holder, slotId, ["git", "checkout", branch], null, ct).ConfigureAwait(false);
        if (checkout.Ok) { return; }
        var created = await ExecAsync(holder, slotId, ["git", "checkout", "-b", branch], null, ct).ConfigureAwait(false);
        if (!created.Ok) { throw new InvalidOperationException($"Slot '{slotId}' acquired, but git checkout '{branch}' failed: {DevContainerSlotPoolHelpers.RedactLeaseTokens(created.Stderr, leaseToken)}"); }
    }

    public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default)
        => ExecAsync(holder, slotId, command, workingDirectory, null, ct);

    public async Task<CompartmentExecResult> ExecAsync(
        string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ArgumentNullException.ThrowIfNull(command);
        if (command.Count == 0) { throw new ArgumentException("Exec command cannot be empty.", nameof(command)); }
        var leaseToken = await ResolveLeaseTokenAsync(normalizedHolder, slotId.Trim(), ct).ConfigureAwait(false);
        var sanitizedEnv = environment is { Count: > 0 }
            ? environment
                .Where(static kv => !ChildEnvironmentPolicy.IsBlockedSecretVariableName(kv.Key))
                .ToDictionary(static kv => kv.Key, static kv => kv.Value, StringComparer.Ordinal)
            : null;
        if (sanitizedEnv is { Count: 0 }) { sanitizedEnv = null; }
        var payload = DevContainerSlotPoolHelpers.SerializePayload(
            new OrchestratorExecRequest(slotId.Trim(), leaseToken, [.. command], string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory.Trim(), Env: sanitizedEnv),
            DevContainersJsonContext.Default.OrchestratorExecRequest);
        var exec = DevContainerSlotPoolHelpers.DeserializePayload(await CallCheckedAsync("exec", payload, ct).ConfigureAwait(false), DevContainersJsonContext.Default.OrchestratorExecResponse, "exec");
        return new CompartmentExecResult(exec.ExitCode == 0, exec.ExitCode, DevContainerSlotPoolHelpers.RedactLeaseTokens(exec.Stdout, leaseToken), DevContainerSlotPoolHelpers.RedactLeaseTokens(exec.Stderr, leaseToken));
    }

    private async Task<string> ResolveLeaseTokenAsync(string holder, string slotId, CancellationToken ct)
    {
        if (_leaseTokens.TryOpen(holder, slotId, out var leaseToken)) { return leaseToken; }
        _ = await ResumeAsync(holder, slotId, ct).ConfigureAwait(false);
        return _leaseTokens.TryOpen(holder, slotId, out leaseToken)
            ? leaseToken : throw new InvalidOperationException($"No active lease token is available for holder '{holder}' on slot '{slotId}'.");
    }

    public async Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectSlugOrPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var fsResp = await SlotFsAsync(new OrchestratorSlotFsRequest("read", "@main", projectSlugOrPath.Trim(), relativePath.Trim(), StartLine: startLine, EndLine: endLine), ct).ConfigureAwait(false);
        return fsResp.Content ?? string.Empty;
    }

    public async Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        var payload = DevContainerSlotPoolHelpers.SerializePayload(new OrchestratorParkRequest(slotId.Trim(), normalizedHolder), DevContainersJsonContext.Default.OrchestratorParkRequest);
        var park = DevContainerSlotPoolHelpers.DeserializePayload(await CallCheckedAsync("park", payload, ct).ConfigureAwait(false), DevContainersJsonContext.Default.OrchestratorParkResponse, "park");
        return new CompartmentSlotLease(park.SlotId, string.Empty, normalizedHolder, DevContainerSlotPoolHelpers.ParseSlotState(park.State), DefaultWorkspacePath);
    }

    public async Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        var payload = DevContainerSlotPoolHelpers.SerializePayload(new OrchestratorResumeRequest(slotId.Trim(), normalizedHolder), DevContainersJsonContext.Default.OrchestratorResumeRequest);
        var resumed = DevContainerSlotPoolHelpers.DeserializePayload(await CallCheckedAsync("resume", payload, ct).ConfigureAwait(false), DevContainersJsonContext.Default.OrchestratorResumeResponse, "resume");
        if (!string.IsNullOrWhiteSpace(resumed.LeaseToken)) { _leaseTokens.Store(normalizedHolder, resumed.SlotId, resumed.LeaseToken); }
        return new CompartmentSlotLease(resumed.SlotId, !string.IsNullOrWhiteSpace(resumed.ProjectKey) ? resumed.ProjectKey : resumed.ProjectLabel, resumed.Holder,
            DevContainerSlotPoolHelpers.ParseSlotState(resumed.State), DevContainerSlotPoolHelpers.ResolveWorkspacePath(resumed.WorkspacePaths),
            DevContainerSlotPoolHelpers.ExtractMappedPort(resumed.ForwardPorts), resumed.AllowedHosts, DateTimeOffset.UtcNow);
    }

    public async Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
    {
        var normalizedHolder = NormalizeBrainHolder(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        var payload = DevContainerSlotPoolHelpers.SerializePayload(
            new OrchestratorReleaseRequest(slotId.Trim(), normalizedHolder, DevContainerSlotPoolHelpers.IsEphemeralSlotHolder(normalizedHolder)),
            DevContainersJsonContext.Default.OrchestratorReleaseRequest);
        _ = await CallCheckedAsync("release", payload, ct).ConfigureAwait(false);
        _leaseTokens.Remove(normalizedHolder, slotId.Trim());
    }

    public async Task<OrchestratorSlotFsResponse> SlotFsAsync(OrchestratorSlotFsRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var payload = DevContainerSlotPoolHelpers.SerializePayload(request, DevContainersJsonContext.Default.OrchestratorSlotFsRequest);
        return DevContainerSlotPoolHelpers.DeserializePayload(await CallCheckedAsync("fs", payload, ct).ConfigureAwait(false), DevContainersJsonContext.Default.OrchestratorSlotFsResponse, "fs");
    }

    public async Task<OrchestratorAuthUnlockResponse> AuthUnlockAsync(string? key, string? project, string kind, string token, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var normalizedKind = string.IsNullOrWhiteSpace(kind) ? "forge" : kind.Trim().ToLowerInvariant();
        var payload = DevContainerSlotPoolHelpers.SerializePayload(new OrchestratorAuthUnlockRequest(key?.Trim(), project?.Trim(), normalizedKind, token), DevContainersJsonContext.Default.OrchestratorAuthUnlockRequest);
        return DevContainerSlotPoolHelpers.DeserializePayload(await CallCheckedAsync("auth_unlock", payload, ct).ConfigureAwait(false), DevContainersJsonContext.Default.OrchestratorAuthUnlockResponse, "auth_unlock");
    }

    internal bool HasStoredLeaseToken(string holder, string slotId) => _leaseTokens.TryOpen(NormalizeBrainHolder(holder), slotId.Trim(), out _);
    public void Dispose() => _leaseTokens.Dispose();
    internal static string NormalizeBrainHolder(string holder) => DevContainerSlotPoolHelpers.NormalizeBrainHolder(holder);
    internal static CompartmentSlotState ParseSlotState(string? raw) => DevContainerSlotPoolHelpers.ParseSlotState(raw);
    internal string NextRequestId() => $"ic-{Interlocked.Increment(ref _seq)}";

    private async Task<OrchestratorIpcEnvelopeResponse> CallCheckedAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var resp = await _transport.CallAsync(method, payload, ct).ConfigureAwait(false);
        if (!resp.Ok) { throw new OrchestratorIpcException(resp.Error?.Code ?? "ERR_INTERNAL", resp.Error?.Message ?? $"Orchestrator method '{method}' failed.", resp.Error?.Hint); }
        return resp;
    }
}
