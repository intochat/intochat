using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("devbox.neuron-state")]
[ExportableState]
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
        Key: key,
        Lifecycle: Lifecycle,
        Placement: Placement,
        RepoSlugOrUrl: RepoSlugOrUrl,
        ActiveBranch: ActiveBranch,
        HeadSha: HeadSha,
        Worktrees: Worktrees,
        UpdatedAt: UpdatedAt,
        Detail: Detail);
}

[Neuron("devbox")]
internal sealed class DevBoxNeuron(DevBoxBackendRouter router) : Neuron<DevBoxNeuronState>, IDevBox
{
    public async Task<DevBoxInfo> EnsureReady(DevBoxSpec? spec = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        await Check("devbox.ensure-ready", new DevBoxPlacementStickyRule(State.Placement, spec));

        var placement = State.Placement.Kind == DevBoxPlacementKind.Unassigned
            ? await router.ResolveInitialPlacementAsync(Id.Brain, spec, ct)
            : string.IsNullOrWhiteSpace(State.Placement.WorkspaceRoot) && !string.IsNullOrWhiteSpace(spec?.WorkspaceRoot)
                ? State.Placement with { WorkspaceRoot = spec.WorkspaceRoot.Trim() }
                : State.Placement;

        var reachable = await router.IsPlacementReachableAsync(Id.Brain, placement, ct);
        if (!reachable)
        {
            var offline = State with
            {
                Placement = placement,
                Lifecycle = DevBoxLifecycleState.Offline,
                UpdatedAt = Context.Time.GetUtcNow(),
                Detail = $"Sticky placement {placement.Kind} is currently unreachable.",
            };
            await Store(offline);
            return offline.ToInfo(Id.Key);
        }

        var resp = await router.DispatchAsync(
            Id.Brain,
            placement,
            new DevBoxAgentRequest(
                JobId: NewJobId(),
                BrainId: Id.Brain.Value,
                DevBoxKey: Id.Key,
                Operation: "ensure-ready"),
            ct);

        if (!resp.Ok)
        {
            var errored = State with
            {
                Placement = placement,
                Lifecycle = DevBoxLifecycleState.Error,
                UpdatedAt = Context.Time.GetUtcNow(),
                Detail = resp.Error,
            };
            await Store(errored);
            return errored.ToInfo(Id.Key);
        }

        var next = State with
        {
            Placement = placement with { WorkspaceRoot = resp.WorkspaceRoot ?? placement.WorkspaceRoot },
            Lifecycle = DevBoxLifecycleState.Ready,
            RepoSlugOrUrl = spec?.RepoSlugOrUrl ?? State.RepoSlugOrUrl,
            ActiveBranch = resp.ActiveBranch ?? spec?.DefaultBranch ?? State.ActiveBranch,
            HeadSha = resp.HeadSha ?? State.HeadSha,
            UpdatedAt = Context.Time.GetUtcNow(),
            Detail = null,
        };
        await Store(next);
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
        if (State.Placement.Kind == DevBoxPlacementKind.Unassigned)
        {
            return;
        }

        _ = await router.DispatchAsync(
            Id.Brain,
            State.Placement,
            new DevBoxAgentRequest(
                JobId: NewJobId(),
                BrainId: Id.Brain.Value,
                DevBoxKey: Id.Key,
                Operation: "hibernate"),
            ct);

        await Store(State with
        {
            Lifecycle = DevBoxLifecycleState.Hibernated,
            UpdatedAt = Context.Time.GetUtcNow(),
            Detail = "Hibernated",
        });
    }

    public async Task GitInit(string defaultBranch = "main", CancellationToken ct = default)
    {
        RequireSameBrain();
        await Check("devbox.git-init", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "git-init", DefaultBranch: defaultBranch),
            ct);

        await Store(State with
        {
            ActiveBranch = resp.ActiveBranch ?? defaultBranch,
            HeadSha = resp.HeadSha ?? State.HeadSha,
            UpdatedAt = Context.Time.GetUtcNow(),
        });
    }

    public async Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(repoSlugOrUrl);
        await Check("devbox.git-clone", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "git-clone", RepoSlugOrUrl: repoSlugOrUrl, Branch: branch),
            ct);

        await Store(State with
        {
            RepoSlugOrUrl = repoSlugOrUrl.Trim(),
            ActiveBranch = resp.ActiveBranch ?? branch ?? State.ActiveBranch,
            HeadSha = resp.HeadSha ?? State.HeadSha,
            UpdatedAt = Context.Time.GetUtcNow(),
        });
    }

    public async Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        await Check("devbox.fork-worktree", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "fork-worktree", Branch: branchName, BaseRef: baseRef),
            ct);

        var lease = RequireLease(resp.CreatedWorktree);
        await Store(State with
        {
            Worktrees = [.. State.Worktrees, lease],
            UpdatedAt = Context.Time.GetUtcNow(),
        });
        return lease;
    }

    [ReadOnlyCall]
    public async Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default)
    {
        await Check("devbox.git-diff", new DevBoxReadyRule(State.Placement, State.Lifecycle));
        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "git-diff", WorktreeId: worktreeId),
            ct);
        return resp.Diff ?? string.Empty;
    }

    public async Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        await Check("devbox.git-commit", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "git-commit", WorktreeId: worktreeId, CommitMessage: message),
            ct);

        var sha = resp.CommitSha ?? resp.HeadSha ?? string.Empty;
        if (string.IsNullOrWhiteSpace(worktreeId) && !string.IsNullOrWhiteSpace(sha))
        {
            await Store(State with { HeadSha = sha, UpdatedAt = Context.Time.GetUtcNow() });
        }

        return sha;
    }

    [DigitalBrain.Access.PersonOnly]
    public async Task GitPush(string branch, string expectedCommitSha, string? worktreeId = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        if (caller.Actor is not (Actor.Person or Actor.Kernel))
        {
            throw new UnauthorizedAccessException("GitPush is [PersonOnly] and refuses agent or app callers.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCommitSha);
        await Check("devbox.git-push", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var statusResp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "status", WorktreeId: worktreeId),
            ct);
        await Check("devbox.git-push", new DevBoxExpectedShaRule(expectedCommitSha, statusResp.HeadSha ?? string.Empty));

        _ = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "git-push",
                WorktreeId: worktreeId,
                Branch: branch,
                ExpectedCommitSha: expectedCommitSha),
            ct);
    }

    [ReadOnlyCall]
    public async Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default)
    {
        await Check("devbox.list-files", new DevBoxReadyRule(State.Placement, State.Lifecycle));
        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "list-files", WorktreeId: worktreeId, RelativeDir: relativeDir),
            ct);
        return resp.Files ?? [];
    }

    [ReadOnlyCall]
    public async Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        await Check("devbox.read-file", new DevBoxReadyRule(State.Placement, State.Lifecycle));
        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "read-file", WorktreeId: worktreeId, RelativePath: relativePath),
            ct);
        return resp.Content ?? string.Empty;
    }

    public async Task WriteFile(string relativePath, string content, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);
        await Check("devbox.write-file", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        _ = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, Id.Key, "write-file", WorktreeId: worktreeId, RelativePath: relativePath, Content: content),
            ct);
    }

    public async Task<DevBoxCommandResult> Exec(
        string executable,
        string[] args,
        string? workingSubdir = null,
        string? worktreeId = null,
        int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(args);
        await Check("devbox.exec", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "exec",
                WorktreeId: worktreeId,
                Executable: executable,
                Args: args,
                WorkingSubdir: workingSubdir,
                TimeoutSeconds: timeoutSeconds),
            ct);
        return resp.CommandResult ?? new DevBoxCommandResult(0, string.Empty, string.Empty, 0);
    }

    private async Task<DevBoxAgentResponse> ExecuteOrThrowAsync(DevBoxAgentRequest request, CancellationToken ct)
    {
        var resp = await router.DispatchAsync(Id.Brain, State.Placement, request, ct);
        return EnsureSuccess(resp, request.Operation);
    }

    private static DevBoxAgentResponse EnsureSuccess(DevBoxAgentResponse resp, string operation)
        => resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? $"DevBox operation '{operation}' failed.");

    private static WorktreeLease RequireLease(WorktreeLease? lease)
        => lease ?? throw new InvalidOperationException("DevBox did not return a WorktreeLease.");

    private static string NewJobId() => "dbx-" + Guid.NewGuid().ToString("N")[..12];
}
