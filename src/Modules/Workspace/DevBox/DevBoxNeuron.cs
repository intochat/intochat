using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("devbox.state")]
internal sealed record DevBoxNeuronState
{
    [Id(0)] public DevBoxLifecycleState Lifecycle { get; init; } = DevBoxLifecycleState.Uninitialized;
    [Id(1)] public DevBoxPlacement Placement { get; init; } = new();
    [Id(2)] public string? RepoSlugOrUrl { get; init; }
    [Id(3)] public string? ActiveBranch { get; init; }
    [Id(4)] public string? HeadSha { get; init; }
    [Id(5)] public WorktreeLease[] Worktrees { get; init; } = [];
    [Id(6)] public DateTimeOffset UpdatedAt { get; init; }
    [Id(7)] public string? Detail { get; init; }

    public DevBoxInfo ToInfo(string key) => new(
        key, Lifecycle, Placement, RepoSlugOrUrl, ActiveBranch, HeadSha, Worktrees, UpdatedAt, Detail);
}

[Neuron("devbox.devbox")]
internal sealed class DevBoxNeuron(DevBoxBackendRouter router) : Neuron<DevBoxNeuronState>, IDevBox
{
    private const int MaxGrainExecSeconds = 100;

    public async Task<DevBoxInfo> EnsureReady(DevBoxSpec? spec = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        DevBoxLifecycleHelper.RequireAuthorizedWorkspaceRootCaller(caller, spec);
        await Check("devbox.ensure-ready", new DevBoxPlacementStickyRule(State.Placement, spec)).ConfigureAwait(true);

        var initial = State.Placement.Kind == DevBoxPlacementKind.Unassigned
            ? await router.ResolveInitialPlacementAsync(Id.Brain, spec, ct).ConfigureAwait(true) : null;
        var placement = DevBoxLifecycleHelper.ResolvePlacementForEnsure(State, initial, spec);
        var now = Context.Time.GetUtcNow();

        if (!await router.IsPlacementReachableAsync(Id.Brain, placement, ct).ConfigureAwait(true))
        {
            var (offline, sig) = DevBoxLifecycleHelper.BuildOfflineTransition(State, placement, Id.Key, now);
            await Save(offline, sig).ConfigureAwait(true);
            return offline.ToInfo(Id.Key);
        }
        var resp = await router.DispatchAsync(Id.Brain, placement, NewRequest("ensure-ready", workspaceRoot: placement.WorkspaceRoot), ct).ConfigureAwait(true);
        var (next, readySig) = resp.Ok
            ? DevBoxLifecycleHelper.BuildReadyTransition(State, placement, resp, spec, Id.Key, now)
            : DevBoxLifecycleHelper.BuildErrorTransition(State, placement, resp.Error, Id.Key, now);
        await Save(next, readySig).ConfigureAwait(true);
        return next.ToInfo(Id.Key);
    }

    [ReadOnlyCall]
    public Task<DevBoxInfo> Status(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.ToInfo(Id.Key));
    }

    public async Task Hibernate(CancellationToken ct = default)
    {
        RequireSameBrain();
        if (State.Placement.Kind == DevBoxPlacementKind.Unassigned) { return; }
        _ = await router.DispatchAsync(Id.Brain, State.Placement, NewRequest("hibernate", workspaceRoot: State.Placement.WorkspaceRoot), ct).ConfigureAwait(true);
        var now = Context.Time.GetUtcNow();
        var next = State with { Lifecycle = DevBoxLifecycleState.Hibernated, UpdatedAt = now, Detail = "Hibernated" };
        await Save(next, DevBoxLifecycleHelper.BuildReadySignal(next, Id.Key, now)).ConfigureAwait(true);
    }

    public async Task GitInit(string defaultBranch = "main", CancellationToken ct = default)
    {
        RequireSameBrain();
        await Check("devbox.git-init", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var req = NewRequest("git-init", workspaceRoot: State.Placement.WorkspaceRoot) with { DefaultBranch = defaultBranch };
        var resp = await ExecuteOrThrowAsync(req, ct).ConfigureAwait(true);
        var now = Context.Time.GetUtcNow();
        var next = State with { ActiveBranch = resp.ActiveBranch ?? defaultBranch, HeadSha = resp.HeadSha ?? State.HeadSha, UpdatedAt = now };
        await Save(next, new DevBoxGitChanged(Id.Key, "git-init", next.ActiveBranch, next.HeadSha, null, now)).ConfigureAwait(true);
    }

    public async Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(repoSlugOrUrl);
        await Check("devbox.git-clone", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var req = NewRequest("git-clone", workspaceRoot: State.Placement.WorkspaceRoot) with { RepoSlugOrUrl = repoSlugOrUrl, Branch = branch };
        var resp = await ExecuteOrThrowAsync(req, ct).ConfigureAwait(true);
        var now = Context.Time.GetUtcNow();
        var next = State with { RepoSlugOrUrl = repoSlugOrUrl.Trim(), ActiveBranch = resp.ActiveBranch ?? branch ?? State.ActiveBranch, HeadSha = resp.HeadSha ?? State.HeadSha, UpdatedAt = now };
        await Save(next, new DevBoxGitChanged(Id.Key, "git-clone", next.ActiveBranch, next.HeadSha, null, now)).ConfigureAwait(true);
    }

    public async Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        await Check("devbox.fork-worktree", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var req = NewRequest("fork-worktree", workspaceRoot: State.Placement.WorkspaceRoot) with { Branch = branchName, BaseRef = baseRef };
        var resp = await ExecuteOrThrowAsync(req, ct).ConfigureAwait(true);
        var lease = resp.CreatedWorktree ?? throw new InvalidOperationException("DevBox did not return a WorktreeLease.");
        var now = Context.Time.GetUtcNow();
        await Save(State with { Worktrees = [.. State.Worktrees, lease], UpdatedAt = now },
            new DevBoxGitChanged(Id.Key, "fork-worktree", lease.BranchName, lease.BaseSha, lease.WorktreeId, now)).ConfigureAwait(true);
        return lease;
    }

    [ReadOnlyCall]
    public async Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default)
    {
        await Check("devbox.git-diff", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var resp = await ExecuteOrThrowAsync(NewRequest("git-diff", worktreeId, State.Placement.WorkspaceRoot), ct).ConfigureAwait(true);
        return resp.Diff ?? string.Empty;
    }

    public async Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        await Check("devbox.git-commit", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var req = NewRequest("git-commit", worktreeId, State.Placement.WorkspaceRoot) with { CommitMessage = message };
        var resp = await ExecuteOrThrowAsync(req, ct).ConfigureAwait(true);
        var now = Context.Time.GetUtcNow();
        var sha = resp.CommitSha ?? resp.HeadSha ?? string.Empty;
        var sig = new DevBoxGitChanged(Id.Key, "git-commit", State.ActiveBranch, sha, worktreeId, now);
        if (string.IsNullOrWhiteSpace(worktreeId) && !string.IsNullOrWhiteSpace(sha)) { await Save(State with { HeadSha = sha, UpdatedAt = now }, sig).ConfigureAwait(true); }
        else { await Publish(sig).ConfigureAwait(true); }
        return sha;
    }

    [PersonOnly]
    public async Task GitPush(string branch, string expectedCommitSha, string? worktreeId = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        if (caller.Actor is not (Actor.Person or Actor.Kernel)) { throw new UnauthorizedAccessException("GitPush is [PersonOnly] and refuses agent or app callers."); }
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCommitSha);
        await Check("devbox.git-push", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var status = await ExecuteOrThrowAsync(NewRequest("status", worktreeId, State.Placement.WorkspaceRoot), ct).ConfigureAwait(true);
        await Check("devbox.git-push", new DevBoxExpectedShaRule(expectedCommitSha, status.HeadSha ?? string.Empty)).ConfigureAwait(true);
        _ = await ExecuteOrThrowAsync(NewRequest("git-push", worktreeId, State.Placement.WorkspaceRoot) with { Branch = branch, ExpectedCommitSha = expectedCommitSha }, ct).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(Id.Key, "git-push", branch, expectedCommitSha, worktreeId, Context.Time.GetUtcNow())).ConfigureAwait(true);
    }

    [ReadOnlyCall]
    public async Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default)
    {
        await Check("devbox.list-files", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var resp = await ExecuteOrThrowAsync(NewRequest("list-files", worktreeId, State.Placement.WorkspaceRoot) with { RelativeDir = relativeDir }, ct).ConfigureAwait(true);
        return resp.Files ?? [];
    }

    [ReadOnlyCall]
    public async Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        await Check("devbox.read-file", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var resp = await ExecuteOrThrowAsync(NewRequest("read-file", worktreeId, State.Placement.WorkspaceRoot) with { RelativePath = relativePath }, ct).ConfigureAwait(true);
        return resp.Content ?? string.Empty;
    }

    public async Task WriteFile(string relativePath, string content, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);
        await Check("devbox.write-file", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        _ = await ExecuteOrThrowAsync(NewRequest("write-file", worktreeId, State.Placement.WorkspaceRoot) with { RelativePath = relativePath, Content = content }, ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "write-file", relativePath, worktreeId, null, Context.Time.GetUtcNow())).ConfigureAwait(true);
    }

    public async Task<DevBoxCommandResult> Exec(
        string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(args);
        await Check("devbox.exec", new DevBoxReadyRule(State.Placement, State.Lifecycle)).ConfigureAwait(true);
        var req = NewRequest("exec", worktreeId, State.Placement.WorkspaceRoot) with
        {
            Executable = executable,
            Args = args,
            WorkingSubdir = workingSubdir,
            TimeoutSeconds = Math.Clamp(timeoutSeconds, 1, MaxGrainExecSeconds),
        };
        var resp = await router.DispatchAsync(Id.Brain, State.Placement, req, ct).ConfigureAwait(true);
        if (!resp.Ok && resp.CommandResult is null) { throw new InvalidOperationException(resp.Error ?? "DevBox operation 'exec' failed."); }
        var result = resp.CommandResult ?? new DevBoxCommandResult(0, string.Empty, string.Empty, 0);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "exec", executable, worktreeId, result.ExitCode, Context.Time.GetUtcNow())).ConfigureAwait(true);
        return result;
    }

    private DevBoxAgentRequest NewRequest(string op, string? worktreeId = null, string? workspaceRoot = null)
        => new("dbx-" + Guid.NewGuid().ToString("N")[..12], Id.Brain.Value, Id.Key, op, WorktreeId: worktreeId, WorkspaceRoot: workspaceRoot);

    private async Task<DevBoxAgentResponse> ExecuteOrThrowAsync(DevBoxAgentRequest request, CancellationToken ct)
    {
        var resp = await router.DispatchAsync(Id.Brain, State.Placement, request, ct).ConfigureAwait(true);
        return resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? $"DevBox operation '{request.Operation}' failed.");
    }
}
