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
        var caller = RequireSameBrain();
        if (!string.IsNullOrWhiteSpace(spec?.WorkspaceRoot)
            && caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module))
        {
            throw new UnauthorizedAccessException(
                $"Binding a custom WorkspaceRoot requires a Person, Kernel, or Module caller (received {caller.Actor.GetType().Name}).");
        }

        await Check("devbox.ensure-ready", new DevBoxPlacementStickyRule(State.Placement, spec));

        var requestedWorkspaceRoot = string.IsNullOrWhiteSpace(spec?.WorkspaceRoot)
            ? null
            : spec.WorkspaceRoot.Trim();

        var placement = State.Placement.Kind == DevBoxPlacementKind.Unassigned
            ? await router.ResolveInitialPlacementAsync(Id.Brain, spec, ct)
            : (string.IsNullOrWhiteSpace(State.Placement.WorkspaceRoot) || State.Lifecycle is DevBoxLifecycleState.Uninitialized or DevBoxLifecycleState.Error) && requestedWorkspaceRoot is not null
                ? State.Placement with { WorkspaceRoot = requestedWorkspaceRoot }
                : State.Placement;

        if (requestedWorkspaceRoot is not null && string.IsNullOrWhiteSpace(placement.WorkspaceRoot))
        {
            placement = placement with { WorkspaceRoot = requestedWorkspaceRoot };
        }

        var now = Context.Time.GetUtcNow();
        var reachable = await router.IsPlacementReachableAsync(Id.Brain, placement, ct);
        if (!reachable)
        {
            var offline = State with
            {
                Placement = placement,
                Lifecycle = DevBoxLifecycleState.Offline,
                UpdatedAt = now,
                Detail = $"Sticky placement {placement.Kind} is currently unreachable.",
            };
            await Save(offline, new DevBoxReadyChanged(
                Id.Key,
                offline.Lifecycle,
                offline.Placement.Kind,
                offline.Placement.WorkspaceRoot,
                offline.ActiveBranch,
                offline.HeadSha,
                now));
            return offline.ToInfo(Id.Key);
        }

        var resp = await router.DispatchAsync(
            Id.Brain,
            placement,
            new DevBoxAgentRequest(
                JobId: NewJobId(),
                BrainId: Id.Brain.Value,
                DevBoxKey: Id.Key,
                Operation: "ensure-ready",
                WorkspaceRoot: placement.WorkspaceRoot),
            ct);

        if (!resp.Ok)
        {
            var errorPlacement = State.Placement.Kind == DevBoxPlacementKind.Unassigned
                ? placement with { WorkspaceRoot = null }
                : State.Placement;
            var errored = State with
            {
                Placement = errorPlacement,
                Lifecycle = DevBoxLifecycleState.Error,
                UpdatedAt = now,
                Detail = resp.Error,
            };
            await Save(errored, new DevBoxReadyChanged(
                Id.Key,
                errored.Lifecycle,
                errored.Placement.Kind,
                errored.Placement.WorkspaceRoot,
                errored.ActiveBranch,
                errored.HeadSha,
                now));
            return errored.ToInfo(Id.Key);
        }

        var next = State with
        {
            Placement = placement with { WorkspaceRoot = resp.WorkspaceRoot ?? placement.WorkspaceRoot },
            Lifecycle = DevBoxLifecycleState.Ready,
            RepoSlugOrUrl = spec?.RepoSlugOrUrl ?? State.RepoSlugOrUrl,
            ActiveBranch = resp.ActiveBranch ?? spec?.DefaultBranch ?? State.ActiveBranch,
            HeadSha = resp.HeadSha ?? State.HeadSha,
            UpdatedAt = now,
            Detail = null,
        };
        await Save(next, new DevBoxReadyChanged(
            Id.Key,
            next.Lifecycle,
            next.Placement.Kind,
            next.Placement.WorkspaceRoot,
            next.ActiveBranch,
            next.HeadSha,
            now));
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
                Operation: "hibernate",
                WorkspaceRoot: State.Placement.WorkspaceRoot),
            ct);

        var now = Context.Time.GetUtcNow();
        var next = State with
        {
            Lifecycle = DevBoxLifecycleState.Hibernated,
            UpdatedAt = now,
            Detail = "Hibernated",
        };
        await Save(next, new DevBoxReadyChanged(
            Id.Key,
            next.Lifecycle,
            next.Placement.Kind,
            next.Placement.WorkspaceRoot,
            next.ActiveBranch,
            next.HeadSha,
            now));
    }

    public async Task GitInit(string defaultBranch = "main", CancellationToken ct = default)
    {
        RequireSameBrain();
        await Check("devbox.git-init", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "git-init",
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                DefaultBranch: defaultBranch),
            ct);

        var now = Context.Time.GetUtcNow();
        var next = State with
        {
            ActiveBranch = resp.ActiveBranch ?? defaultBranch,
            HeadSha = resp.HeadSha ?? State.HeadSha,
            UpdatedAt = now,
        };
        await Save(next, new DevBoxGitChanged(
            Id.Key,
            "git-init",
            next.ActiveBranch,
            next.HeadSha,
            WorktreeId: null,
            now));
    }

    public async Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(repoSlugOrUrl);
        await Check("devbox.git-clone", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "git-clone",
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                RepoSlugOrUrl: repoSlugOrUrl,
                Branch: branch),
            ct);

        var now = Context.Time.GetUtcNow();
        var next = State with
        {
            RepoSlugOrUrl = repoSlugOrUrl.Trim(),
            ActiveBranch = resp.ActiveBranch ?? branch ?? State.ActiveBranch,
            HeadSha = resp.HeadSha ?? State.HeadSha,
            UpdatedAt = now,
        };
        await Save(next, new DevBoxGitChanged(
            Id.Key,
            "git-clone",
            next.ActiveBranch,
            next.HeadSha,
            WorktreeId: null,
            now));
    }

    public async Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        await Check("devbox.fork-worktree", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "fork-worktree",
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                Branch: branchName,
                BaseRef: baseRef),
            ct);

        var lease = RequireLease(resp.CreatedWorktree);
        var now = Context.Time.GetUtcNow();
        var next = State with
        {
            Worktrees = [.. State.Worktrees, lease],
            UpdatedAt = now,
        };
        await Save(next, new DevBoxGitChanged(
            Id.Key,
            "fork-worktree",
            lease.BranchName,
            lease.BaseSha,
            lease.WorktreeId,
            now));
        return lease;
    }

    [ReadOnlyCall]
    public async Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default)
    {
        await Check("devbox.git-diff", new DevBoxReadyRule(State.Placement, State.Lifecycle));
        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "git-diff",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot),
            ct);
        return resp.Diff ?? string.Empty;
    }

    public async Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        await Check("devbox.git-commit", new DevBoxReadyRule(State.Placement, State.Lifecycle));

        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "git-commit",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                CommitMessage: message),
            ct);

        var now = Context.Time.GetUtcNow();
        var sha = resp.CommitSha ?? resp.HeadSha ?? string.Empty;
        var signal = new DevBoxGitChanged(
            Id.Key,
            "git-commit",
            State.ActiveBranch,
            sha,
            worktreeId,
            now);

        if (string.IsNullOrWhiteSpace(worktreeId) && !string.IsNullOrWhiteSpace(sha))
        {
            await Save(State with { HeadSha = sha, UpdatedAt = now }, signal);
        }
        else
        {
            await Publish(signal);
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
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "status",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot),
            ct);
        await Check("devbox.git-push", new DevBoxExpectedShaRule(expectedCommitSha, statusResp.HeadSha ?? string.Empty));

        _ = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "git-push",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                Branch: branch,
                ExpectedCommitSha: expectedCommitSha),
            ct);

        await Publish(new DevBoxGitChanged(
            Id.Key,
            "git-push",
            branch,
            expectedCommitSha,
            worktreeId,
            Context.Time.GetUtcNow()));
    }

    [ReadOnlyCall]
    public async Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default)
    {
        await Check("devbox.list-files", new DevBoxReadyRule(State.Placement, State.Lifecycle));
        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "list-files",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                RelativeDir: relativeDir),
            ct);
        return resp.Files ?? [];
    }

    [ReadOnlyCall]
    public async Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        await Check("devbox.read-file", new DevBoxReadyRule(State.Placement, State.Lifecycle));
        var resp = await ExecuteOrThrowAsync(
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "read-file",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                RelativePath: relativePath),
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
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "write-file",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                RelativePath: relativePath,
                Content: content),
            ct);

        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "write-file",
            relativePath,
            worktreeId,
            ExitCode: null,
            Context.Time.GetUtcNow()));
    }

    // Orleans messaging ResponseTimeout is 120s; synchronous Exec inside a grain turn must finish before ResponseTimeout
    // so callers receive a structured DevBoxCommandResult(TimedOut: true) rather than a severed Orleans grain timeout.
    private const int MaxGrainExecSeconds = 100;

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

        var resp = await router.DispatchAsync(Id.Brain, State.Placement, request: new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                Id.Key,
                "exec",
                WorktreeId: worktreeId,
                WorkspaceRoot: State.Placement.WorkspaceRoot,
                Executable: executable,
                Args: args,
                WorkingSubdir: workingSubdir,
                TimeoutSeconds: Math.Clamp(timeoutSeconds, 1, MaxGrainExecSeconds)), ct);
        if (!resp.Ok && resp.CommandResult is null)
        {
            throw new InvalidOperationException(resp.Error ?? "DevBox operation 'exec' failed.");
        }
        var result = resp.CommandResult ?? new DevBoxCommandResult(0, string.Empty, string.Empty, 0);
        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "exec",
            executable,
            worktreeId,
            result.ExitCode,
            Context.Time.GetUtcNow()));
        return result;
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
