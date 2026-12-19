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

[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class DevContainerTools(
    McpCaller caller,
    ILogger<DevContainerTools> logger,
    ICompartmentSlotPool? slotPool = null,
    IOrchestratorSlotOperations? slotOperations = null,
    IHttpContextAccessor? httpContextAccessor = null) : KernelToolBase(caller, logger, httpContextAccessor)
{
    internal const string StatusName = "devcontainer_status";
    internal const string AcquireName = "devcontainer_acquire";
    internal const string ExecName = "devcontainer_exec";
    internal const string FsName = "devcontainer_fs";
    internal const string ParkName = "devcontainer_park";
    internal const string ResumeName = "devcontainer_resume";
    internal const string ReleaseName = "devcontainer_release";

    private ICompartmentSlotPool RequirePool()
        => slotPool ?? throw new InvalidOperationException("DevContainer slot pool is not registered in this host.");

    private IOrchestratorSlotOperations RequireSlotOps()
        => slotOperations ?? throw new InvalidOperationException("DevContainer slot filesystem operations are not registered in this host.");

    private static string BuildScopedHolder(BrainId brain, string? holder)
    {
        var prefix = $"brain/{brain.Value}/";
        var suffix = string.IsNullOrWhiteSpace(holder) ? "mcp" : holder.Trim();
        return suffix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? suffix : $"{prefix}{suffix}";
    }

    private static DevContainerSlotResult ToResult(CompartmentSlotLease lease)
        => new(lease.SlotId, lease.ProjectKey, lease.Holder, lease.State.ToString(),
            lease.WorkspacePath, lease.MappedLoopbackPort, lease.AllowedEgressHosts?.ToArray(), lease.AcquiredAt);

    [McpServerTool(Name = StatusName), Description("Inspect DevContainer slot pool RAM/CPU telemetry, active/parked slots, and orchestrator reachability.")]
    public Task<CallToolResult> Status(
        [Description("Optional project slug or key filter.")] string? project = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(StatusName);
            var snapshot = await RequirePool().GetPoolSnapshotAsync(project, cancellationToken).ConfigureAwait(false);
            var brainPrefix = $"brain/{brainId.Value}/";
            var scopedSlots = snapshot.Slots.Where(s => s.Holder.StartsWith(brainPrefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            var result = new DevContainerStatusResult(
                snapshot.Connected, snapshot.Paused, snapshot.PoolRamLimitBytes, snapshot.LiveRamUsedBytes, snapshot.PoolCpuLimitCores,
                scopedSlots.Count(static s => s.State == CompartmentSlotState.Active),
                scopedSlots.Count(static s => s.State == CompartmentSlotState.Parked),
                snapshot.QueuedExecCount, scopedSlots.Select(ToResult).ToArray());
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DevContainerStatusResult);
        });

    [McpServerTool(Name = AcquireName), Description("Acquire or reuse an orchestrated DevContainer slot for a project/branch. Lease tokens stay strictly server-side.")]
    public Task<CallToolResult> Acquire(
        [Description("Project slug or path to acquire a DevContainer slot for.")] string project,
        [Description("Optional git branch name to check out inside the acquired slot.")] string? branch = null,
        [Description("Optional holder suffix (scoped automatically to the caller's brain).")] string? holder = null,
        [Description("Optional egress host allowlist for the slot.")] string[]? allowHosts = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(AcquireName);
            ArgumentException.ThrowIfNullOrWhiteSpace(project);
            var lease = await RequirePool().AcquireAsync(BuildScopedHolder(brainId, holder), project, branch, allowHosts, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(ToResult(lease), KernelMcpJsonContext.Default.DevContainerSlotResult);
        });

    [McpServerTool(Name = ExecName), Description("Execute a build, test, or lint command inside a leased DevContainer slot using server-side lease token custody.")]
    public Task<CallToolResult> Exec(
        [Description("Target slot identifier.")] string slotId,
        [Description("Command argv array to execute inside the slot.")] string[] command,
        [Description("Optional working directory inside the slot.")] string? cwd = null,
        [Description("Optional environment variables (sensitive tokens are sanitized).")] Dictionary<string, string>? env = null,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<DevContainerTools>(() => ExecCoreAsync(slotId, command, cwd, env, holder, cancellationToken));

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
        => ExecuteAsync<DevContainerTools>(() => FsCoreAsync(op, target, project, path, subdir, pattern, startLine, endLine, content, holder, cancellationToken));

    [McpServerTool(Name = ParkName), Description("Park (hibernate) an idle DevContainer slot between turns to reclaim RAM under POOL_RAM_LIMIT.")]
    public Task<CallToolResult> Park(
        [Description("Target slot identifier to park.")] string slotId,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ParkName);
            ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
            var lease = await RequirePool().ParkAsync(BuildScopedHolder(brainId, holder), slotId, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(ToResult(lease), KernelMcpJsonContext.Default.DevContainerSlotResult);
        });

    [McpServerTool(Name = ResumeName), Description("Restore a parked DevContainer slot by slot id or project target.")]
    public Task<CallToolResult> Resume(
        [Description("Target slot identifier or project to resume.")] string target,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ResumeName);
            ArgumentException.ThrowIfNullOrWhiteSpace(target);
            var lease = await RequirePool().ResumeAsync(BuildScopedHolder(brainId, holder), target, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(ToResult(lease), KernelMcpJsonContext.Default.DevContainerSlotResult);
        });

    [McpServerTool(Name = ReleaseName), Description("Release a DevContainer slot and purge its server-side lease token.")]
    public Task<CallToolResult> Release(
        [Description("Target slot identifier to release.")] string slotId,
        [Description("Optional holder suffix matching the acquire call.")] string? holder = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<DevContainerTools>(async () =>
        {
            var brainId = AuthorizeBrain(ReleaseName);
            ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
            var scopedHolder = BuildScopedHolder(brainId, holder);
            await RequirePool().ReleaseAsync(scopedHolder, slotId, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(new DevContainerReleaseResult(slotId.Trim(), scopedHolder, true), KernelMcpJsonContext.Default.DevContainerReleaseResult);
        });

    private async Task<CallToolResult> ExecCoreAsync(
        string slotId, string[] command, string? cwd, Dictionary<string, string>? env, string? holder, CancellationToken cancellationToken)
    {
        var brainId = AuthorizeBrain(ExecName);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ArgumentNullException.ThrowIfNull(command);
        if (command.Length == 0)
        {
            throw new ArgumentException("Exec command cannot be empty.", nameof(command));
        }

        var scopedHolder = BuildScopedHolder(brainId, holder);
        var exec = await RunPoolExecAsync(scopedHolder, slotId, command, cwd, env, cancellationToken).ConfigureAwait(false);
        return McpToolResults.Json(
            new DevContainerExecResult(slotId.Trim(), exec.Ok, exec.ExitCode, exec.Stdout, exec.Stderr),
            KernelMcpJsonContext.Default.DevContainerExecResult);
    }

    private Task<CompartmentExecResult> RunPoolExecAsync(
        string scopedHolder, string slotId, string[] command, string? cwd, Dictionary<string, string>? env, CancellationToken cancellationToken)
    {
        var pool = RequirePool();
        if (env is not { Count: > 0 })
        {
            return pool.ExecAsync(scopedHolder, slotId, command, cwd, cancellationToken);
        }

        return pool is DevContainerSlotPoolClient concreteClient
            ? concreteClient.ExecAsync(scopedHolder, slotId, command, cwd, env, cancellationToken)
            : throw new NotSupportedException("Custom environment variables require a DevContainerSlotPoolClient-backed slot pool.");
    }

    private async Task<CallToolResult> FsCoreAsync(
        string op, string target, string? project, string? path, string? subdir, string? pattern,
        int? startLine, int? endLine, string? content, string? holder, CancellationToken cancellationToken)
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
        await EnsureFsOwnershipAsync(brainId, normalizedOp, normalizedTarget, normalizedProject, holder, cancellationToken).ConfigureAwait(false);

        var response = await RequireSlotOps().SlotFsAsync(
            new OrchestratorSlotFsRequest(
                normalizedOp, normalizedTarget, normalizedProject,
                string.IsNullOrWhiteSpace(path) ? null : path.Trim(),
                string.IsNullOrWhiteSpace(subdir) ? null : subdir.Trim(),
                string.IsNullOrWhiteSpace(pattern) ? null : pattern,
                startLine, endLine, content),
            cancellationToken).ConfigureAwait(false);
        return McpToolResults.Json(
            new DevContainerFsResult(response.Target, response.Path, response.Content, response.Sha256, response.Matches, response.Diff, response.SizeBytes, response.Truncated),
            KernelMcpJsonContext.Default.DevContainerFsResult);
    }

    private async Task EnsureFsOwnershipAsync(
        BrainId brainId, string normalizedOp, string normalizedTarget, string? normalizedProject, string? holder, CancellationToken cancellationToken)
    {
        if (string.Equals(normalizedTarget, "@main", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(normalizedOp, "write", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Write operations are not permitted against '@main'.");
            }

            return;
        }

        var scopedHolder = BuildScopedHolder(brainId, holder);
        var ownsSlot = slotPool is DevContainerSlotPoolClient concretePool && concretePool.HasStoredLeaseToken(scopedHolder, normalizedTarget);
        if (!ownsSlot)
        {
            var snapshot = await RequirePool().GetPoolSnapshotAsync(normalizedProject, cancellationToken).ConfigureAwait(false);
            ownsSlot = snapshot.Slots.Any(s => string.Equals(s.SlotId, normalizedTarget, StringComparison.Ordinal) && string.Equals(s.Holder, scopedHolder, StringComparison.OrdinalIgnoreCase));
        }

        if (!ownsSlot)
        {
            throw new UnauthorizedAccessException($"Slot '{normalizedTarget}' is not owned by holder '{scopedHolder}'.");
        }
    }
}
