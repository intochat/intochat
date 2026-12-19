using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

public sealed class WorkTreeService : IWorkTree
{
    public const string AuthorName = "Ino";
    public const string AuthorEmail = "ino@intochat.io";

    private static readonly WorkTreeOptions DefaultOptions = new();
    private readonly WorkTreeOptions _options;
    private readonly RepositoryAllowlist _allowlist;
    private readonly SandboxVolumeHost _volumes;
    private readonly WorkTreeGitInspector _inspector;
    private readonly WorkTreeProvisioning _provisioning;
    private readonly WorkTreeVerificationPipeline _verification;

    internal static string? ParseGitHubOwnerRepo(string? remoteUrl) => GitHubRemoteParser.ParseOwnerRepo(remoteUrl);

    public WorkTreeService(
        IConfiguration? configuration = null,
        WorkTreeOptions? options = null,
        ILogger<WorkTreeService>? logger = null)
    {
        _options = options ?? DefaultOptions;
        var resolvedLogger = logger ?? NullLogger<WorkTreeService>.Instance;
        _allowlist = new RepositoryAllowlist(configuration, _options, resolvedLogger);
        var git = new GitCommandRunner(_options, resolvedLogger);
        _volumes = new SandboxVolumeHost(_options, resolvedLogger);
        _inspector = new WorkTreeGitInspector(git, resolvedLogger);
        _provisioning = new WorkTreeProvisioning(_options, _allowlist, git, _volumes, _inspector, resolvedLogger);
        _verification = new WorkTreeVerificationPipeline(_options, git, _volumes, _inspector);
    }

    public string HomeDirectory => _allowlist.HomeDirectory;
    public WorkTreeBackendKind Backend => _options.Backend;
    public void RegisterRepository(RegisteredRepository repository) => _allowlist.Register(repository);
    public IReadOnlyList<RegisteredRepository> ListRepositories() => _allowlist.List();
    public RegisteredRepository ResolveRepository(RepositoryId repositoryId) => _allowlist.Resolve(repositoryId);

    public async Task<WorkTreeLease> PrepareAsync(
        RepositoryId repositoryId, string runId, string goal, BranchName? baseBranch = null, CancellationToken ct = default)
        => (await PrepareParallelAsync(repositoryId, runId, goal, instanceCount: 1, baseBranch, ct).ConfigureAwait(false))[0];

    public Task<IReadOnlyList<WorkTreeLease>> PrepareParallelAsync(
        RepositoryId repositoryId, string runId, string goal, int instanceCount, BranchName? baseBranch = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(repositoryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(instanceCount, 0);
        return _provisioning.PrepareParallelAsync(repositoryId, runId, goal, instanceCount, baseBranch, ct);
    }

    public Task<ChangeSet> VerifyAndCommitAsync(WorkTreeLease lease, string commitMessage, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);
        return _verification.VerifyAndCommitAsync(lease, commitMessage, ct);
    }

    public Task<ChangeSet> VerifyAndAmendAsync(WorkTreeLease lease, CommitSha expectedPreviousHead, string commitMessage, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(expectedPreviousHead);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);
        return _verification.VerifyAndAmendAsync(lease, expectedPreviousHead, commitMessage, ct);
    }

    public Task<string> PushAsync(WorkTreeLease lease, CommitSha approvedSha, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(approvedSha);
        return _verification.PushAsync(lease, approvedSha, ct);
    }

    public Task<string?> CreateDraftPullRequestAsync(WorkTreeLease lease, string prTitle, string prBody, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentException.ThrowIfNullOrWhiteSpace(prTitle);
        return _verification.CreateDraftPullRequestAsync(lease, prTitle, prBody, ct);
    }

    public async Task<PublishedPrResult> PublishAsync(
        WorkTreeLease lease, CommitSha approvedSha, string prTitle, string prBody, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(approvedSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(prTitle);
        var pushedRef = await PushAsync(lease, approvedSha, ct).ConfigureAwait(false);
        var prUrl = await CreateDraftPullRequestAsync(lease, prTitle, prBody, ct).ConfigureAwait(false);
        await CleanupAsync(lease, ct).ConfigureAwait(false);
        return new PublishedPrResult(approvedSha, BranchName.Parse(lease.BranchName), pushedRef, prUrl);
    }

    public Task<CommitSha> MergeLocalAsync(WorkTreeLease lease, CommitSha approvedSha, string targetBranch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(approvedSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetBranch);
        return _verification.MergeLocalAsync(lease, approvedSha, targetBranch, ct);
    }

    public async Task CleanupAsync(WorkTreeLease lease, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var gate = _volumes.GateFor(lease.SourceRepoPath);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _inspector.RemoveWorktreeDirectoryAsync(lease.SourceRepoPath, lease.TreePath, ct).ConfigureAwait(false);
            _volumes.CleanupLeaseVolumeDirectory(lease);
        }
        finally { gate.Release(); }
    }

    public async Task CleanupParallelAsync(IReadOnlyList<WorkTreeLease> leases, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(leases);
        foreach (var lease in leases) { await CleanupAsync(lease, ct).ConfigureAwait(false); }
    }

    public static Task VerifyTripleGitLockAsync(WorkTreeLease lease, CancellationToken ct = default) => WorkTreeGitGuards.VerifyTripleGitLockAsync(lease, ct);
    public static string? WithoutCredentials(string? remoteUrl) => WorkTreeGitGuards.WithoutCredentials(remoteUrl);
}
