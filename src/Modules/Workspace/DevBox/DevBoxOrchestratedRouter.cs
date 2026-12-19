using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxOrchestratedRouter(IServiceProvider services)
{
    public async Task<DevBoxAgentResponse> DispatchAsync(
        BrainId brainId, DevBoxPlacement placement, DevBoxAgentRequest request, CancellationToken ct)
    {
        var pool = services.GetService<ICompartmentSlotPool>();
        if (pool is null)
        {
            return new DevBoxAgentResponse(Ok: false, Error: "OrchestratedSlot compartment pool (ICompartmentSlotPool) is not registered.");
        }
        var slotOps = services.GetService<IOrchestratorSlotOperations>();
        var proxyBridge = services.GetService<SlotProxyAuthBridge>();
        var idleTracker = services.GetService<OrchestratedSlotIdleTracker>()
            ?? new OrchestratedSlotIdleTracker(pool, services.GetService<IConfiguration>(), proxyBridge: proxyBridge);
        var holder = brainId.Value.StartsWith("brain/", StringComparison.Ordinal) ? brainId.Value : $"brain/{brainId.Value}";
        var scopeKey = string.IsNullOrWhiteSpace(request.WorktreeId) ? request.DevBoxKey : request.WorktreeId.Trim();
        var project = ResolveProject(request);

        var pre = await TryHandleNonSlotOpsAsync(pool, slotOps, idleTracker, proxyBridge, placement, request, holder, scopeKey, project, ct).ConfigureAwait(false);
        if (pre is not null) { return pre; }

        var slot = await idleTracker.EnsureActiveSlotAsync(
            holder, scopeKey, project, request.Branch, !string.IsNullOrWhiteSpace(request.WorktreeId) ? request.WorktreeId.Trim() : placement.MachineId, ct).ConfigureAwait(false);
        return await DispatchSlotOperationAsync(pool, slotOps, holder, slot, request, ct).ConfigureAwait(false);
    }

    private static string ResolveProject(DevBoxAgentRequest request)
        => !string.IsNullOrWhiteSpace(request.RepoSlugOrUrl) ? request.RepoSlugOrUrl.Trim()
        : !string.IsNullOrWhiteSpace(request.WorkspaceRoot) ? request.WorkspaceRoot.Trim()
        : DevContainerSlotPoolClient.DefaultWorkspacePath;

    private static async Task<DevBoxAgentResponse?> TryHandleNonSlotOpsAsync(
        ICompartmentSlotPool pool, IOrchestratorSlotOperations? slotOps, OrchestratedSlotIdleTracker idleTracker,
        SlotProxyAuthBridge? proxyBridge, DevBoxPlacement placement, DevBoxAgentRequest request,
        string holder, string scopeKey, string project, CancellationToken ct)
    {
        if (string.Equals(request.Operation, "hibernate", StringComparison.OrdinalIgnoreCase))
        {
            var explicitId = !string.IsNullOrWhiteSpace(request.WorktreeId) ? request.WorktreeId.Trim() : placement.MachineId;
            var parked = await idleTracker.ParkSlotAsync(holder, scopeKey, explicitId, ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: parked?.SlotId ?? explicitId,
                WorkspaceRoot: parked?.WorkspacePath ?? placement.WorkspaceRoot ?? DevContainerSlotPoolClient.DefaultWorkspacePath);
        }
        if (string.Equals(request.Operation, "read-file", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(request.WorktreeId))
        {
            if (string.IsNullOrWhiteSpace(request.RelativePath)) { return new DevBoxAgentResponse(Ok: false, Error: "RelativePath is required for read-file."); }
            var content = await pool.ReadReadOnlyMainFileAsync(project, request.RelativePath, ct: ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: "@main", WorkspaceRoot: DevContainerSlotPoolClient.DefaultWorkspacePath, Content: content);
        }
        if (string.Equals(request.Operation, "list-files", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(request.WorktreeId) && slotOps is not null)
        {
            var listResp = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("list", "@main", Project: project, Subdir: request.RelativeDir), ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: "@main", WorkspaceRoot: DevContainerSlotPoolClient.DefaultWorkspacePath, Files: listResp.Matches ?? []);
        }
        if (string.Equals(request.Operation, "fork-worktree", StringComparison.OrdinalIgnoreCase))
        {
            return await ForkWorktreeSlotAsync(pool, proxyBridge, holder, project, request, ct).ConfigureAwait(false);
        }
        return null;
    }

    private static async Task<DevBoxAgentResponse> ForkWorktreeSlotAsync(
        ICompartmentSlotPool pool, SlotProxyAuthBridge? proxyBridge, string holder, string project, DevBoxAgentRequest request, CancellationToken ct)
    {
        var forked = await pool.AcquireAsync(holder, project, request.Branch, extraAllowedHosts: null, ct).ConfigureAwait(false);
        if (proxyBridge is not null) { _ = await proxyBridge.PrepareSlotOnAcquireAsync(forked.SlotId, project, ct).ConfigureAwait(false); }
        return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: forked.SlotId, WorkspaceRoot: forked.WorkspacePath,
            CreatedWorktree: new WorktreeLease(forked.SlotId, request.Branch ?? "HEAD", request.BaseRef ?? "main", string.Empty, forked.WorkspacePath, forked.AcquiredAt));
    }

    private static Task<DevBoxAgentResponse> DispatchSlotOperationAsync(
        ICompartmentSlotPool pool, IOrchestratorSlotOperations? slotOps, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
        => request.Operation.ToLowerInvariant() switch
        {
            "ensure-ready" or "status" => Task.FromResult(new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, ActiveBranch: request.Branch)),
            "read-file" => ReadSlotFileAsync(pool, slotOps, holder, slot, request, ct),
            "write-file" => WriteSlotFileAsync(pool, slotOps, holder, slot, request, ct),
            "list-files" => ListSlotFilesAsync(pool, slotOps, holder, slot, request, ct),
            "exec" => ExecInSlotAsync(pool, holder, slot, request, ct),
            "git-clone" => GitCloneInSlotAsync(pool, holder, slot, request, ct),
            "git-diff" => GitDiffInSlotAsync(pool, holder, slot, ct),
            "git-commit" => GitCommitInSlotAsync(pool, holder, slot, request, ct),
            "git-push" => GitPushInSlotAsync(pool, holder, slot, request, ct),
            _ => Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: $"Operation '{request.Operation}' is not supported on OrchestratedSlot placement.")),
        };

    private static async Task<DevBoxAgentResponse> ReadSlotFileAsync(
        ICompartmentSlotPool pool, IOrchestratorSlotOperations? slotOps, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RelativePath)) { return new DevBoxAgentResponse(Ok: false, Error: "RelativePath is required for read-file."); }
        if (slotOps is not null)
        {
            var fsRead = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("read", slot.SlotId, Path: request.RelativePath), ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Content: fsRead.Content ?? string.Empty);
        }
        var catRes = await pool.ExecAsync(holder, slot.SlotId, ["cat", request.RelativePath], slot.WorkspacePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: catRes.Ok, Error: catRes.Ok ? null : catRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Content: catRes.Stdout);
    }

    private static async Task<DevBoxAgentResponse> WriteSlotFileAsync(
        ICompartmentSlotPool pool, IOrchestratorSlotOperations? slotOps, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RelativePath)) { return new DevBoxAgentResponse(Ok: false, Error: "RelativePath is required for write-file."); }
        if (slotOps is not null)
        {
            _ = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("write", slot.SlotId, Path: request.RelativePath, Content: request.Content ?? string.Empty), ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
        }
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(request.Content ?? string.Empty));
        var writeRes = await pool.ExecAsync(holder, slot.SlotId, ["sh", "-c", "mkdir -p \"$(dirname \"$1\")\" && printf '%s' \"$2\" | base64 -d > \"$1\"", "sh", request.RelativePath, encoded], slot.WorkspacePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: writeRes.Ok, Error: writeRes.Ok ? null : writeRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
    }

    private static async Task<DevBoxAgentResponse> ListSlotFilesAsync(
        ICompartmentSlotPool pool, IOrchestratorSlotOperations? slotOps, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        if (slotOps is not null)
        {
            var fsList = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("list", slot.SlotId, Subdir: request.RelativeDir), ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Files: fsList.Matches ?? []);
        }
        var dir = string.IsNullOrWhiteSpace(request.RelativeDir) ? "." : request.RelativeDir;
        var findRes = await pool.ExecAsync(holder, slot.SlotId, ["find", dir, "-maxdepth", "4", "-type", "f"], slot.WorkspacePath, ct).ConfigureAwait(false);
        var files = findRes.Ok ? findRes.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        return new DevBoxAgentResponse(Ok: findRes.Ok, Error: findRes.Ok ? null : findRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Files: files);
    }

    private static async Task<DevBoxAgentResponse> ExecInSlotAsync(
        ICompartmentSlotPool pool, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Executable)) { return new DevBoxAgentResponse(Ok: false, Error: "Executable is required for exec."); }
        var cmd = new List<string>(1 + (request.Args?.Length ?? 0)) { request.Executable };
        if (request.Args is { Length: > 0 }) { cmd.AddRange(request.Args); }
        var cwd = string.IsNullOrWhiteSpace(request.WorkingSubdir) ? slot.WorkspacePath : $"{slot.WorkspacePath.TrimEnd('/')}/{request.WorkingSubdir.TrimStart('/')}";
        var execRes = await pool.ExecAsync(holder, slot.SlotId, cmd, cwd, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: execRes.Ok, Error: execRes.Ok ? null : execRes.Stderr, ExecutedByMachineId: slot.SlotId,
            WorkspaceRoot: slot.WorkspacePath, CommandResult: new DevBoxCommandResult(execRes.ExitCode, execRes.Stdout, execRes.Stderr, 0));
    }

    private static async Task<DevBoxAgentResponse> GitCloneInSlotAsync(
        ICompartmentSlotPool pool, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RepoSlugOrUrl)) { return new DevBoxAgentResponse(Ok: false, Error: "RepoSlugOrUrl is required for git-clone."); }
        var cloneCmd = new List<string> { "git", "clone" };
        if (!string.IsNullOrWhiteSpace(request.Branch)) { cloneCmd.Add("-b"); cloneCmd.Add(request.Branch); }
        cloneCmd.Add(request.RepoSlugOrUrl);
        cloneCmd.Add(".");
        var res = await pool.ExecAsync(holder, slot.SlotId, cloneCmd, slot.WorkspacePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: res.Ok, Error: res.Ok ? null : res.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, ActiveBranch: request.Branch);
    }

    private static async Task<DevBoxAgentResponse> GitDiffInSlotAsync(ICompartmentSlotPool pool, string holder, TrackedCompartmentSlot slot, CancellationToken ct)
    {
        var res = await pool.ExecAsync(holder, slot.SlotId, ["git", "diff"], slot.WorkspacePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: res.Ok, Error: res.Ok ? null : res.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Diff: res.Stdout);
    }

    private static async Task<DevBoxAgentResponse> GitCommitInSlotAsync(
        ICompartmentSlotPool pool, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        var addRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "add", "-A"], slot.WorkspacePath, ct).ConfigureAwait(false);
        if (!addRes.Ok) { return new DevBoxAgentResponse(Ok: false, Error: addRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath); }
        var commitRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "commit", "-m", request.CommitMessage ?? "chore: slot commit"], slot.WorkspacePath, ct).ConfigureAwait(false);
        if (!commitRes.Ok) { return new DevBoxAgentResponse(Ok: false, Error: commitRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath); }
        var shaRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "rev-parse", "HEAD"], slot.WorkspacePath, ct).ConfigureAwait(false);
        var sha = shaRes.Stdout.Trim();
        return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, CommitSha: sha, HeadSha: sha);
    }

    private static async Task<DevBoxAgentResponse> GitPushInSlotAsync(
        ICompartmentSlotPool pool, string holder, TrackedCompartmentSlot slot, DevBoxAgentRequest request, CancellationToken ct)
    {
        var pushRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "push", "origin", request.Branch ?? "HEAD"], slot.WorkspacePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: pushRes.Ok, Error: pushRes.Ok ? null : pushRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
    }
}
