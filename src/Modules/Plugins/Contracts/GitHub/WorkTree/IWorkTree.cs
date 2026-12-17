using System.Globalization;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

public enum WorkTreeBackendKind
{
    LocalGit = 0,
    ContainerVolume = 1,
}

public sealed record RegisteredRepository(
    string Id,
    string LocalPath,
    string? GitHubRepo = null,
    string? DefaultBaseBranch = null,
    string? RemoteCloneUrl = null,
    bool LocalOnly = false);

public sealed record WorkTreeLease(
    string RunId,
    string RepositoryId,
    string SourceRepoPath,
    string TreePath,
    string RealGitDirPath,
    string GitPointerSha256Hex,
    string BaseBranch,
    string BaseCommitSha,
    string BranchName,
    string? GitHubRepo = null,
    string? OriginUrl = null,
    string? LeaseId = null,
    int InstanceIndex = 0,
    WorkTreeBackendKind Backend = WorkTreeBackendKind.LocalGit,
    string? VolumeId = null)
{
    [JsonIgnore]
    public string WorkspacePath => TreePath;

    [JsonIgnore]
    public string EffectiveLeaseId => string.IsNullOrWhiteSpace(LeaseId)
        ? BuildLeaseId(RepositoryId, RunId, InstanceIndex)
        : LeaseId;

    public static string BuildLeaseId(string repositoryId, string runId, int instanceIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instanceIndex);
        var safeRepo = WorkTree.BranchName.SanitizeSegment(string.IsNullOrWhiteSpace(repositoryId) ? "repo" : repositoryId);
        var safeRun = WorkTree.BranchName.SanitizeSegment(string.IsNullOrWhiteSpace(runId) ? "run" : runId);
        return string.Create(CultureInfo.InvariantCulture, $"{safeRepo}-{safeRun}-{instanceIndex}");
    }
}

public sealed record PublishedPrResult(
    CommitSha Commit,
    BranchName Branch,
    string PushedRef,
    string? PullRequestUrl);

public sealed record CoderEditResult(
    string Summary,
    IReadOnlyList<string> TouchedFiles,
    string ModelId);

public interface IWorkTree
{
    IReadOnlyList<RegisteredRepository> ListRepositories();

    void RegisterRepository(RegisteredRepository repository);

    RegisteredRepository ResolveRepository(RepositoryId repositoryId);

    Task<WorkTreeLease> PrepareAsync(
        RepositoryId repositoryId,
        string runId,
        string goal,
        BranchName? baseBranch = null,
        CancellationToken ct = default);

    async Task<IReadOnlyList<WorkTreeLease>> PrepareParallelAsync(
        RepositoryId repositoryId,
        string runId,
        string goal,
        int instanceCount,
        BranchName? baseBranch = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(instanceCount, 0);
        if (instanceCount == 1)
        {
            return [await PrepareAsync(repositoryId, runId, goal, baseBranch, ct).ConfigureAwait(false)];
        }

        var leases = new List<WorkTreeLease>(instanceCount);
        try
        {
            for (var i = 0; i < instanceCount; i++)
            {
                var shardRunId = string.Create(CultureInfo.InvariantCulture, $"w{i + 1}-{runId}");
                var prepared = await PrepareAsync(repositoryId, shardRunId, goal, baseBranch, ct).ConfigureAwait(false);
                leases.Add(prepared with
                {
                    LeaseId = WorkTreeLease.BuildLeaseId(prepared.RepositoryId, runId, i),
                    InstanceIndex = i,
                });
            }

            return leases;
        }
        catch
        {
            foreach (var lease in leases)
            {
                await CleanupAsync(lease, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
    }

    Task<ChangeSet> VerifyAndCommitAsync(
        WorkTreeLease lease,
        string commitMessage,
        CancellationToken ct = default);

    Task<ChangeSet> VerifyAndAmendAsync(
        WorkTreeLease lease,
        CommitSha expectedPreviousHead,
        string commitMessage,
        CancellationToken ct = default)
        => VerifyAndCommitAsync(lease, commitMessage, ct);

    Task<string> PushAsync(
        WorkTreeLease lease,
        CommitSha approvedSha,
        CancellationToken ct = default);

    Task<string?> CreateDraftPullRequestAsync(
        WorkTreeLease lease,
        string prTitle,
        string prBody,
        CancellationToken ct = default);

    Task<PublishedPrResult> PublishAsync(
        WorkTreeLease lease,
        CommitSha approvedSha,
        string prTitle,
        string prBody,
        CancellationToken ct = default);

    Task<CommitSha> MergeLocalAsync(
        WorkTreeLease lease,
        CommitSha approvedSha,
        string targetBranch,
        CancellationToken ct = default)
        => throw new NotSupportedException("Local merge is not supported by this worktree implementation.");

    Task CleanupAsync(WorkTreeLease lease, CancellationToken ct = default);

    async Task CleanupParallelAsync(IReadOnlyList<WorkTreeLease> leases, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(leases);
        foreach (var lease in leases)
        {
            await CleanupAsync(lease, ct).ConfigureAwait(false);
        }
    }
}
