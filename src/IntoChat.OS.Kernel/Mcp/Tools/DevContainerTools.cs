using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed record DevContainerSlotResult(
    string SlotId,
    string ProjectKey,
    string Holder,
    string State,
    string WorkspacePath,
    int? MappedLoopbackPort,
    string[]? AllowedEgressHosts,
    DateTimeOffset? AcquiredAt);

public sealed record DevContainerStatusResult(
    bool Connected,
    bool Paused,
    long PoolRamLimitBytes,
    long LiveRamUsedBytes,
    double? PoolCpuLimitCores,
    int ActiveSlots,
    int ParkedSlots,
    int QueuedExecCount,
    DevContainerSlotResult[] Slots);

public sealed record DevContainerExecResult(
    string SlotId,
    bool Ok,
    int ExitCode,
    string Stdout,
    string Stderr);

public sealed record DevContainerFsResult(
    string Target,
    string? Path,
    string? Content,
    string? Sha256,
    string[]? Matches,
    string? Diff,
    long SizeBytes,
    bool Truncated);

public sealed record DevContainerReleaseResult(
    string SlotId,
    string Holder,
    bool Released);

/// <summary>
/// MCP tool suite for managing orchestrated DevContainer slots via <see cref="ICompartmentSlotPool"/>
/// and <see cref="IOrchestratorSlotOperations"/>. Lease tokens remain strictly in server-side
/// <c>LeaseTokenStore</c> custody and are never returned in MCP JSON payloads.
/// </summary>
[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class DevContainerTools(
    McpCaller caller,
    ILogger<DevContainerTools> logger,
    ICompartmentSlotPool? slotPool = null,
    IOrchestratorSlotOperations? slotOperations = null,
    IHttpContextAccessor? httpContextAccessor = null)
{
    internal const string StatusName = "devcontainer_status";
    internal const string AcquireName = "devcontainer_acquire";
    internal const string ExecName = "devcontainer_exec";
    internal const string FsName = "devcontainer_fs";
    internal const string ParkName = "devcontainer_park";
    internal const string ResumeName = "devcontainer_resume";
    internal const string ReleaseName = "devcontainer_release";

    private readonly ILogger _logger = logger;

    private BrainId AuthorizeBrain(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped)
            || stamped.For is null
            || stamped.RemoteVerified
            || !BrainScope.IsValidId(stamped.Brain.Value))
        {
            throw new UnauthorizedAccessException($"'{tool}' requires an authenticated owner-scoped non-guest brain caller.");
        }

        var isOwnerStanding = stamped.Standing == Standing.Owner;
        var isLocalPresenceCaller = !isOwnerStanding && IsValidLocalPresenceSession(httpContextAccessor?.HttpContext);
        if (!isOwnerStanding && !isLocalPresenceCaller)
        {
            throw new UnauthorizedAccessException($"'{tool}' requires an authenticated owner-scoped non-guest brain caller.");
        }

        return stamped.Brain;
    }

    private static bool IsValidLocalPresenceSession(HttpContext? http)
    {
        if (http is null)
        {
            return false;
        }

        if (EdgeSession.Current(http) is not { Proof: var proof }
            || !string.Equals(proof, CallerProofKinds.Presence, StringComparison.Ordinal))
        {
            return false;
        }

        if (http.Request.Headers.ContainsKey("Forwarded") || http.Request.Headers.ContainsKey("CF-Connecting-IP"))
        {
            return false;
        }

        if (http.Connection.RemoteIpAddress is not { } ip)
        {
            return false;
        }

        return IPAddress.IsLoopback(ip) || (ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4()));
    }

    private ICompartmentSlotPool RequirePool()
        => slotPool ?? throw new InvalidOperationException("DevContainer slot pool is not registered in this host.");

    private IOrchestratorSlotOperations RequireSlotOps()
        => slotOperations ?? throw new InvalidOperationException("DevContainer slot filesystem operations are not registered in this host.");

    private static string BuildScopedHolder(BrainId brain, string? holder)
    {
        var prefix = $"brain/{brain.Value}/";
        var suffix = string.IsNullOrWhiteSpace(holder) ? "mcp" : holder.Trim();
        return suffix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? suffix
            : $"{prefix}{suffix}";
    }

    private static DevContainerSlotResult ToResult(CompartmentSlotLease lease)
        => new(
            SlotId: lease.SlotId,
            ProjectKey: lease.ProjectKey,
            Holder: lease.Holder,
            State: lease.State.ToString(),
            WorkspacePath: lease.WorkspacePath,
            MappedLoopbackPort: lease.MappedLoopbackPort,
            AllowedEgressHosts: lease.AllowedEgressHosts?.ToArray(),
            AcquiredAt: lease.AcquiredAt);

    [McpServerTool(Name = StatusName), Description("Inspect DevContainer slot pool RAM/CPU telemetry, active/parked slots, and orchestrator reachability.")]
    public Task<CallToolResult> Status(
        [Description("Optional project slug or key filter.")] string? project = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            _ = AuthorizeBrain(StatusName);
            var snapshot = await RequirePool().GetPoolSnapshotAsync(project, cancellationToken).ConfigureAwait(false);
            var result = new DevContainerStatusResult(
                Connected: snapshot.Connected,
                Paused: snapshot.Paused,
                PoolRamLimitBytes: snapshot.PoolRamLimitBytes,
                LiveRamUsedBytes: snapshot.LiveRamUsedBytes,
                PoolCpuLimitCores: snapshot.PoolCpuLimitCores,
                ActiveSlots: snapshot.ActiveSlots,
                ParkedSlots: snapshot.ParkedSlots,
                QueuedExecCount: snapshot.QueuedExecCount,
                Slots: snapshot.Slots.Select(ToResult).ToArray());
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DevContainerStatusResult);
        }, _logger);

    [McpServerTool(Name = AcquireName), Description("Acquire or reuse an orchestrated DevContainer slot for a project/branch. Lease tokens stay strictly server-side.")]
    public Task<CallToolResult> Acquire(
        [Description("Project slug or path to acquire a DevContainer slot for.")] string project,
        [Description("Optional git branch name to check out inside the acquired slot.")] string? branch = null,
        [Description("Optional holder suffix (scoped automatically to the caller's brain).")] string? holder = null,
        [Description("Optional egress host allowlist for the slot.")] string[]? allowHosts = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(AcquireName);
            ArgumentException.ThrowIfNullOrWhiteSpace(project);
            var scopedHolder = BuildScopedHolder(brainId, holder);
            var lease = await RequirePool().AcquireAsync(scopedHolder, project, branch, allowHosts, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(ToResult(lease), KernelMcpJsonContext.Default.DevContainerSlotResult);
        }, _logger);

    [McpServerTool(Name = ExecName), Description("Execute a build, test, or lint command inside a leased DevContainer slot using server-side lease token custody.")]
    public Task<CallToolResult> Exec(
        [Description("Target slot identifier.")] string slotId,
        [Description("Command argv array to execute inside the slot.")] string[] command,
        [Description("Optional working directory inside the slot.")] string? cwd = null,
        [Description("Optional environment variables (sensitive tokens are sanitized).")] Dictionary<string, string>? env = null,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ExecName);
            ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
            ArgumentNullException.ThrowIfNull(command);
            if (command.Length == 0)
            {
                throw new ArgumentException("Exec command cannot be empty.", nameof(command));
            }

            var scopedHolder = BuildScopedHolder(brainId, holder);
            var pool = RequirePool();
            var exec = env is { Count: > 0 } && pool is DevContainerSlotPoolClient concreteClient
                ? await concreteClient.ExecAsync(scopedHolder, slotId, command, cwd, env, cancellationToken).ConfigureAwait(false)
                : await pool.ExecAsync(scopedHolder, slotId, command, cwd, cancellationToken).ConfigureAwait(false);
            var result = new DevContainerExecResult(
                SlotId: slotId.Trim(),
                Ok: exec.Ok,
                ExitCode: exec.ExitCode,
                Stdout: exec.Stdout,
                Stderr: exec.Stderr);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DevContainerExecResult);
        }, _logger);

    [McpServerTool(Name = FsName), Description("Read, write, search, or diff files inside a DevContainer slot.")]
    public Task<CallToolResult> Fs(
        [Description("Filesystem operation: 'read', 'write', 'search', or 'diff'.")] string op,
        [Description("Target slot identifier or '@main'.")] string target,
        [Description("Optional project slug or key.")] string? project = null,
        [Description("Optional relative file path inside the slot.")] string? path = null,
        [Description("Optional subdirectory scope.")] string? subdir = null,
        [Description("Optional search pattern.")] string? pattern = null,
        [Description("Optional 1-based start line for read.")] int? startLine = null,
        [Description("Optional 1-based end line for read.")] int? endLine = null,
        [Description("Optional file content for write.")] string? content = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            _ = AuthorizeBrain(FsName);
            ArgumentException.ThrowIfNullOrWhiteSpace(op);
            ArgumentException.ThrowIfNullOrWhiteSpace(target);
            var response = await RequireSlotOps().SlotFsAsync(
                new OrchestratorSlotFsRequest(
                    Op: op.Trim(),
                    Target: target.Trim(),
                    Project: string.IsNullOrWhiteSpace(project) ? null : project.Trim(),
                    Path: string.IsNullOrWhiteSpace(path) ? null : path.Trim(),
                    Subdir: string.IsNullOrWhiteSpace(subdir) ? null : subdir.Trim(),
                    Pattern: string.IsNullOrWhiteSpace(pattern) ? null : pattern,
                    StartLine: startLine,
                    EndLine: endLine,
                    Content: content),
                cancellationToken).ConfigureAwait(false);
            var result = new DevContainerFsResult(
                Target: response.Target,
                Path: response.Path,
                Content: response.Content,
                Sha256: response.Sha256,
                Matches: response.Matches,
                Diff: response.Diff,
                SizeBytes: response.SizeBytes,
                Truncated: response.Truncated);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DevContainerFsResult);
        }, _logger);

    [McpServerTool(Name = ParkName), Description("Park (hibernate) an idle DevContainer slot between turns to reclaim RAM under POOL_RAM_LIMIT.")]
    public Task<CallToolResult> Park(
        [Description("Target slot identifier to park.")] string slotId,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ParkName);
            ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
            var scopedHolder = BuildScopedHolder(brainId, holder);
            var lease = await RequirePool().ParkAsync(scopedHolder, slotId, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(ToResult(lease), KernelMcpJsonContext.Default.DevContainerSlotResult);
        }, _logger);

    [McpServerTool(Name = ResumeName), Description("Restore a parked DevContainer slot by slot id or project target.")]
    public Task<CallToolResult> Resume(
        [Description("Target slot identifier or project to resume.")] string target,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ResumeName);
            ArgumentException.ThrowIfNullOrWhiteSpace(target);
            var scopedHolder = BuildScopedHolder(brainId, holder);
            var lease = await RequirePool().ResumeAsync(scopedHolder, target, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(ToResult(lease), KernelMcpJsonContext.Default.DevContainerSlotResult);
        }, _logger);

    [McpServerTool(Name = ReleaseName), Description("Release a DevContainer slot and purge its server-side lease token.")]
    public Task<CallToolResult> Release(
        [Description("Target slot identifier to release.")] string slotId,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ReleaseName);
            ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
            var scopedHolder = BuildScopedHolder(brainId, holder);
            await RequirePool().ReleaseAsync(scopedHolder, slotId, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(
                new DevContainerReleaseResult(slotId.Trim(), scopedHolder, true),
                KernelMcpJsonContext.Default.DevContainerReleaseResult);
        }, _logger);
}
