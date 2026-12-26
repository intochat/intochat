using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Cloud.DevBox;

[Signal("devbox.ready-changed")]
public sealed record DevBoxReadyChanged(
    string DevBoxKey,
    DevBoxLifecycleState Lifecycle,
    DevBoxPlacementKind PlacementKind,
    string? WorkspaceRoot,
    string? ActiveBranch,
    string? HeadSha,
    DateTimeOffset ObservedAt) : Signal;

[Signal("devbox.git-changed")]
public sealed record DevBoxGitChanged(
    string DevBoxKey,
    string Operation,
    string? Branch,
    string? CommitSha,
    string? WorktreeId,
    DateTimeOffset ObservedAt) : Signal;

[Signal("devbox.workspace-mutated")]
public sealed record DevBoxWorkspaceMutated(
    string DevBoxKey,
    string Operation,
    string Target,
    string? WorktreeId,
    int? ExitCode,
    DateTimeOffset ObservedAt) : Signal;

[NeuronAlias("devbox"), DefaultNeuronType("devbox"), DefaultNeuronKey("main")]
public interface IDevBox
{
    Task<DevBoxInfo> EnsureReady(DevBoxSpec? spec = null, CancellationToken ct = default);
    [ReadOnly] Task<DevBoxInfo> Status(CancellationToken ct = default);
    Task Hibernate(CancellationToken ct = default);

    Task GitInit(string defaultBranch = "main", CancellationToken ct = default);
    Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default);
    Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default);
    [ReadOnly] Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default);
    Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default);
    [IntoChat.Access.PersonOnly] Task GitPush(string branch, string expectedCommitSha, string? worktreeId = null, CancellationToken ct = default);

    [ReadOnly] Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default);
    [ReadOnly] Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default);
    Task WriteFile(string relativePath, string content, string? worktreeId = null, CancellationToken ct = default);

    Task<DevBoxCommandResult> Exec(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default);
}
