using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using DigitalBrain;
using IntoChat.OS.Modules.Apps.DevBox;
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
        => LocalBrainToolAuth.AuthorizeBrain(caller, httpContextAccessor, tool);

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
            var brainId = AuthorizeBrain(StatusName);
            var brainPrefix = $"brain/{brainId.Value}/";
            var snapshot = await RequirePool().GetPoolSnapshotAsync(project, cancellationToken).ConfigureAwait(false);
            var scopedSlots = snapshot.Slots
                .Where(s => s.Holder.StartsWith(brainPrefix, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var result = new DevContainerStatusResult(
                Connected: snapshot.Connected,
                Paused: snapshot.Paused,
                PoolRamLimitBytes: snapshot.PoolRamLimitBytes,
                LiveRamUsedBytes: snapshot.LiveRamUsedBytes,
                PoolCpuLimitCores: snapshot.PoolCpuLimitCores,
                ActiveSlots: scopedSlots.Count(static s => s.State == CompartmentSlotState.Active),
                ParkedSlots: scopedSlots.Count(static s => s.State == CompartmentSlotState.Parked),
                QueuedExecCount: snapshot.QueuedExecCount,
                Slots: scopedSlots.Select(ToResult).ToArray());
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
            CompartmentExecResult exec;
            if (env is { Count: > 0 })
            {
                if (pool is not DevContainerSlotPoolClient concreteClient)
                {
                    throw new NotSupportedException("Custom environment variables require a DevContainerSlotPoolClient-backed slot pool.");
                }

                exec = await concreteClient.ExecAsync(scopedHolder, slotId, command, cwd, env, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                exec = await pool.ExecAsync(scopedHolder, slotId, command, cwd, cancellationToken).ConfigureAwait(false);
            }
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
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(FsName);
            ArgumentException.ThrowIfNullOrWhiteSpace(op);
            ArgumentException.ThrowIfNullOrWhiteSpace(target);

            var normalizedOp = op.Trim().ToLowerInvariant();
            if (normalizedOp is not ("read" or "write" or "search" or "diff"))
            {
                throw new ArgumentException($"Unsupported filesystem operation '{op}'. Allowed operations: read, write, search, diff.", nameof(op));
            }

            var normalizedTarget = target.Trim();
            var normalizedProject = string.IsNullOrWhiteSpace(project) ? null : project.Trim();

            if (string.Equals(normalizedTarget, "@main", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(normalizedOp, "write", StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException("Write operations are not permitted against '@main'.");
                }
            }
            else
            {
                var scopedHolder = BuildScopedHolder(brainId, holder);
                var ownsSlot = slotPool is DevContainerSlotPoolClient concretePool
                    && concretePool.HasStoredLeaseToken(scopedHolder, normalizedTarget);

                if (!ownsSlot)
                {
                    var snapshot = await RequirePool().GetPoolSnapshotAsync(normalizedProject, cancellationToken).ConfigureAwait(false);
                    ownsSlot = snapshot.Slots.Any(s =>
                        string.Equals(s.SlotId, normalizedTarget, StringComparison.Ordinal)
                        && string.Equals(s.Holder, scopedHolder, StringComparison.OrdinalIgnoreCase));
                }

                if (!ownsSlot)
                {
                    throw new UnauthorizedAccessException($"Slot '{normalizedTarget}' is not owned by holder '{scopedHolder}'.");
                }
            }

            var response = await RequireSlotOps().SlotFsAsync(
                new OrchestratorSlotFsRequest(
                    Op: normalizedOp,
                    Target: normalizedTarget,
                    Project: normalizedProject,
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
