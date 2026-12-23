using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.DevBox;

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

[JsonConverter(typeof(JsonStringEnumConverter<DevBoxPlacementKind>))]
[GenerateSerializer, Alias("devbox.placement-kind")]
public enum DevBoxPlacementKind
{
    [JsonStringEnumMemberName("unassigned")]
    Unassigned = 0,

    [JsonStringEnumMemberName("local-direct")]
    LocalDirect = 1,

    [JsonStringEnumMemberName("paired-pc")]
    PairedPc = 2,

    [JsonStringEnumMemberName("cloud-container")]
    CloudContainer = 3,

    [JsonStringEnumMemberName("orchestrated-slot")]
    OrchestratedSlot = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter<DevBoxLifecycleState>))]
[GenerateSerializer, Alias("devbox.lifecycle-state")]
public enum DevBoxLifecycleState
{
    [JsonStringEnumMemberName("uninitialized")]
    Uninitialized = 0,

    [JsonStringEnumMemberName("ready")]
    Ready = 1,

    [JsonStringEnumMemberName("hibernated")]
    Hibernated = 2,

    [JsonStringEnumMemberName("offline")]
    Offline = 3,

    [JsonStringEnumMemberName("error")]
    Error = 4,
}

[GenerateSerializer, Alias("devbox.placement")]
public sealed record DevBoxPlacement(
    [property: Id(0)] DevBoxPlacementKind Kind,
    [property: Id(1)] string? MachineId = null,
    [property: Id(2)] string? Endpoint = null,
    [property: Id(3)] string? WorkspaceRoot = null)
{
    public DevBoxPlacement() : this(DevBoxPlacementKind.Unassigned) { }
}

[GenerateSerializer, Alias("devbox.spec")]
public sealed record DevBoxSpec(
    [property: Id(0)] DevBoxPlacementKind? PreferredPlacement = null,
    [property: Id(1)] string? PreferredMachineId = null,
    [property: Id(2)] string? ContainerEndpoint = null,
    [property: Id(3)] string? WorkspaceRoot = null,
    [property: Id(4)] string? RepoSlugOrUrl = null,
    [property: Id(5)] string? DefaultBranch = null,
    [property: Id(6)] string? ImageTag = null)
{
    public DevBoxSpec() : this(null, null, null, null, null, null, null) { }
}

[GenerateSerializer, Alias("devbox.worktree-lease")]
public sealed record WorktreeLease(
    [property: Id(0)] string WorktreeId,
    [property: Id(1)] string BranchName,
    [property: Id(2)] string BaseRef,
    [property: Id(3)] string BaseSha,
    [property: Id(4)] string RelativePath,
    [property: Id(5)] DateTimeOffset CreatedAt)
{
    public WorktreeLease() : this("", "", "main", "", "", DateTimeOffset.MinValue) { }
}

[GenerateSerializer, Alias("devbox.info")]
public sealed record DevBoxInfo(
    [property: Id(0)] string Key,
    [property: Id(1)] DevBoxLifecycleState Lifecycle,
    [property: Id(2)] DevBoxPlacement Placement,
    [property: Id(3)] string? RepoSlugOrUrl = null,
    [property: Id(4)] string? ActiveBranch = null,
    [property: Id(5)] string? HeadSha = null,
    [property: Id(6)] WorktreeLease[]? Worktrees = null,
    [property: Id(7)] DateTimeOffset UpdatedAt = default,
    [property: Id(8)] string? Detail = null)
{
    public DevBoxInfo() : this("main", DevBoxLifecycleState.Uninitialized, new DevBoxPlacement(), null, null, null, [], DateTimeOffset.MinValue, null) { }
}

[GenerateSerializer, Alias("devbox.command-result")]
public sealed record DevBoxCommandResult(
    [property: Id(0)] int ExitCode,
    [property: Id(1)] string Stdout,
    [property: Id(2)] string Stderr,
    [property: Id(3)] long DurationMs,
    [property: Id(4)] bool TimedOut = false)
{
    public DevBoxCommandResult() : this(0, "", "", 0, false) { }
}

[NeuronAlias("devbox"), DefaultNeuronType("devbox"), DefaultNeuronKey("main")]
public interface IDevBox
{
    Task<DevBoxInfo> EnsureReady(DevBoxSpec? spec = null, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<DevBoxInfo> Status(CancellationToken ct = default);
    Task Hibernate(CancellationToken ct = default);

    Task GitInit(string defaultBranch = "main", CancellationToken ct = default);
    Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default);
    Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default);
    Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default);
    [IntoChat.Access.PersonOnly] Task GitPush(string branch, string expectedCommitSha, string? worktreeId = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly] Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default);
    Task WriteFile(string relativePath, string content, string? worktreeId = null, CancellationToken ct = default);

    Task<DevBoxCommandResult> Exec(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default);
}
