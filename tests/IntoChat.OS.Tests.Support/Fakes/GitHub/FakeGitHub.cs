using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Support.Fakes.GitHub;

/// <summary>Result of delivering a signed GitHub webhook payload through <see cref="FakeGitHub.DeliverAsync"/>.</summary>
public enum WebhookDeliveryResult
{
    Accepted,
    Duplicate,
    Ignored,
    BadRequest,
    Unauthorized,
    Unavailable,
}

/// <summary>
/// In-memory <see cref="IGitHubRepositorySource"/> fake with fluent repository, issue, and pull request seeding
/// plus real HMAC-SHA256 webhook delivery through the hooks route's <see cref="GitHubHookReceiver"/> on both TestOS and Silo:
/// the App's own webhook (/hooks/github/app), and the repository webhooks connections create through <see cref="IGitHubHookApi"/>.
/// </summary>
public sealed class FakeGitHub : IGitHubRepositorySource, IGitHubUserAccess, IGitHubInstallationVerifier, IModuleIntegrations<GitHubModule>, IGitHubHookApi
{
    private readonly Dictionary<long, (string Repository, Uri Url, string Secret)> _repositoryHooks = [];
    private readonly List<(long HookId, DateTimeOffset Since)> _redeliveries = [];
    private long _nextHookId = 700;

    /// <summary>When false, creating a repository webhook is refused, as for a token without webhook permission.</summary>
    public bool AllowRepositoryHooks { get; set; } = true;

    /// <summary>Repository webhooks connections created, by GitHub hook id.</summary>
    public IReadOnlyDictionary<long, (string Repository, Uri Url, string Secret)> RepositoryHooks
    {
        get { lock (_gate) { return new Dictionary<long, (string, Uri, string)>(_repositoryHooks); } }
    }

    /// <summary>Redelivery requests: the repository hook id (0 for the App) and since when.</summary>
    public IReadOnlyList<(long HookId, DateTimeOffset Since)> Redeliveries
    {
        get { lock (_gate) { return [.. _redeliveries]; } }
    }

    /// <summary>Default webhook secret used when none is configured via <see cref="WebhookSecret"/>.</summary>
    public const string DefaultWebhookSecret = "fake-github-webhook-secret-0123456789";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, SeededRepository> _repositories = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RecordedIssueComment> _issueComments = [];
    private readonly List<GitHubReview> _submittedReviews = [];
    private readonly List<(string Branch, string ExpectedCommitSha)> _pushedBranches = [];
    private readonly List<GitHubPrState> _createdPullRequests = [];
    private long _nextRepositoryId = 10_000;
    private long _nextInstallationId = 9_000;
    private long _nextCommentId = 1_000;
    private long _nextReviewId = 5_000;
    private long _appId = 77;
    private string _webhookSecret = DefaultWebhookSecret;

    /// <summary>The next this-many reviews are recorded as posted, then the call fails as if GitHub's response was lost.</summary>
    public int LoseReviewResponses { get; set; }

    public IReadOnlyList<GitHubReview> SubmittedReviews
    {
        get
        {
            lock (_gate)
            {
                return [.. _submittedReviews];
            }
        }
    }

    public IReadOnlyList<(string Branch, string ExpectedCommitSha)> PushedBranches
    {
        get
        {
            lock (_gate)
            {
                return [.. _pushedBranches];
            }
        }
    }

    public IReadOnlyList<GitHubPrState> CreatedPullRequests
    {
        get
        {
            lock (_gate)
            {
                return [.. _createdPullRequests];
            }
        }
    }

    /// <summary>Sets the GitHub App ID advertised to <see cref="GitHubAppRegistration"/>.</summary>
    public FakeGitHub AppId(long appId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(appId, 0);
        lock (_gate)
        {
            _appId = appId;
        }
        return this;
    }

    /// <summary>Sets the App's webhook signing secret, which <see cref="GitHubHookReceiver"/> checks for /hooks/github/app.</summary>
    public FakeGitHub WebhookSecret(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        lock (_gate)
        {
            _webhookSecret = secret;
        }
        return this;
    }

    /// <summary>Seeds a repository identified by <paramref name="slug"/> (<c>owner/name</c>).</summary>
    public FakeGitHub Repository(string slug, long? repositoryId = null, long? installationId = null)
    {
        var (owner, name) = ParseSlug(slug);
        var key = $"{owner}/{name}";
        lock (_gate)
        {
            if (_repositories.TryGetValue(key, out var existing))
            {
                if (repositoryId is { } repoId) { existing.RepositoryId = repoId; }
                if (installationId is { } instId) { existing.InstallationId = instId; }
            }
            else
            {
                _repositories[key] = new SeededRepository(
                    owner,
                    name,
                    repositoryId ?? ++_nextRepositoryId,
                    installationId ?? ++_nextInstallationId);
            }
        }
        return this;
    }

    /// <summary>Seeds an issue on the repository identified by <paramref name="slug"/>.</summary>
    public FakeGitHub Issue(
        string slug,
        int number,
        string title,
        string body = "",
        bool isOpen = true,
        string author = "reporter",
        string[]? labels = null,
        int commentCount = 0,
        string? revision = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked(slug);
            var repoSlug = $"{repo.Owner}/{repo.Name}";
            repo.Issues[number] = new GitHubIssueState
            {
                RepositoryId = repo.RepositoryId,
                Repository = repoSlug,
                Number = number,
                Title = title,
                Body = body,
                FencedBody = GitHubIssueState.FenceUntrustedBody(repoSlug, repo.RepositoryId, number, author, title, body),
                Url = $"https://github.com/{repoSlug}/issues/{number}",
                IsOpen = isOpen,
                Author = author,
                Labels = labels is null ? [] : [.. labels],
                CommentCount = commentCount,
                ObservedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                Revision = revision ?? $"rev-{number}",
            };
        }
        return this;
    }

    /// <summary>Seeds a pull request on the repository identified by <paramref name="slug"/>.</summary>
    public FakeGitHub PullRequest(
        string slug,
        int number,
        string headSha,
        string title = "Pull request",
        bool isOpen = true,
        bool isDraft = false,
        string? baseSha = null,
        string? baseBranch = "main",
        string? revision = null,
        string? ciRevision = null,
        string author = "",
        string? diff = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(headSha);
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked(slug);
            var repoSlug = $"{repo.Owner}/{repo.Name}";
            repo.PullRequests[number] = new GitHubPrState
            {
                RepositoryId = repo.RepositoryId,
                Repository = repoSlug,
                Number = number,
                Title = title,
                Body = "",
                FencedBody = GitHubPrState.FenceUntrustedBody(repoSlug, repo.RepositoryId, number, author, title, ""),
                Url = $"https://github.com/{repoSlug}/pull/{number}",
                IsOpen = isOpen,
                IsDraft = isDraft,
                HeadSha = headSha,
                BaseSha = baseSha ?? new string('0', 40),
                MergeSha = null,
                CiSha = headSha,
                Checks = [],
                ChecksComplete = true,
                ObservedAt = now,
                CreatedAt = now,
                Revision = revision ?? $"pr-{number}-{headSha[..Math.Min(8, headSha.Length)]}",
                CiRevision = ciRevision ?? "ci-ok",
                BaseBranch = baseBranch ?? "main",
                Author = author,
            };
            if (diff is not null)
            {
                repo.PullRequestDiffs[number] = diff;
            }
        }
        return this;
    }

    /// <summary>
    /// Seeds a connected <see cref="GitHubRepositoryNeuron"/> in <paramref name="brain"/> for <paramref name="slug"/>
    /// and registers it in <see cref="IGitHubRepositoryIndex"/> on both TestOS and Silo.
    /// </summary>
    public async Task<NeuronId> ConnectAsync(
        INeuronRuntime runtime,
        BrainId brain,
        string slug,
        string connectionId = "main",
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        long appId;
        long installationId;
        long repositoryId;
        string owner;
        string name;
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked(slug);
            appId = _appId;
            installationId = repo.InstallationId;
            repositoryId = repo.RepositoryId;
            owner = repo.Owner;
            name = repo.Name;
        }

        var connId = new NeuronId(brain, "github", $"connection/github/{connectionId}");
        var fullKey = $"{brain.Value}/{connId.Key}";
        var stateJson = JsonSerializer.Serialize(
            new GitHubRepositoryState
            {
                Status = ConnectionStatus.Connected,
                AuthKind = "app",
                AppId = appId,
                InstallationId = installationId,
                RepositoryId = repositoryId,
                Owner = owner,
                Name = name,
                Account = $"{owner}/{name}",
            },
            RuntimeProtocol.OptionsFor(typeof(GitHubRepositoryState)));

        await runtime.SeedState(connId, stateJson, ct).ConfigureAwait(false);

        var indexId = DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IGitHubRepositoryIndex), IGitHubRepositoryIndex.Key(installationId));
        using (runtime.Edge.Enter(runtime.Edge.Module(GitHubModule.ManifestName, new BrainId(IGitHubRepositoryIndex.SystemBrain))))
        {
            await runtime.Get<IGitHubRepositoryIndex>(indexId).Add(fullKey).ConfigureAwait(false);
        }

        await runtime.Idle().ConfigureAwait(false);
        return connId;
    }

    /// <summary>
    /// Signs <paramref name="payloadJson"/> with HMAC-SHA256 using <paramref name="secret"/> and delivers it to the App's own
    /// webhook, /hooks/github/app, through the real <see cref="GitHubHookReceiver"/> hosted in <paramref name="runtime"/>.
    /// </summary>
    public Task<WebhookDeliveryResult> DeliverAsync(
        INeuronRuntime runtime,
        BrainId brain,
        string eventName,
        string payloadJson,
        string secret,
        CancellationToken ct = default)
    {
        _ = brain;
        return SendAsync(runtime, GitHubHookReceiver.AppHook, eventName, payloadJson, secret, null, ct);
    }

    /// <summary>
    /// Delivers <paramref name="payloadJson"/> to the repository webhook a connection created for the repository, signed with
    /// the secret it registered, as GitHub would.
    /// </summary>
    public Task<WebhookDeliveryResult> DeliverToRepositoryHookAsync(
        INeuronRuntime runtime,
        string owner,
        string name,
        string eventName,
        string payloadJson,
        string? deliveryId = null,
        CancellationToken ct = default)
    {
        (string Repository, Uri Url, string Secret) hook;
        lock (_gate)
        {
            hook = _repositoryHooks.Values.LastOrDefault(h => string.Equals(h.Repository, $"{owner}/{name}", StringComparison.OrdinalIgnoreCase));
        }

        if (hook.Url is null) { throw new InvalidOperationException($"No repository webhook was created for {owner}/{name}."); }
        return SendAsync(runtime, hook.Url.AbsolutePath.Split('/')[^1], eventName, payloadJson, hook.Secret, deliveryId, ct);
    }

    private static async Task<WebhookDeliveryResult> SendAsync(INeuronRuntime runtime, string hook, string eventName, string payloadJson, string secret, string? deliveryId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        ArgumentNullException.ThrowIfNull(payloadJson);
        ArgumentNullException.ThrowIfNull(secret);
        var body = Encoding.UTF8.GetBytes(payloadJson);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-GitHub-Delivery"] = deliveryId ?? Guid.NewGuid().ToString("D"),
            ["X-GitHub-Event"] = eventName,
            ["X-Hub-Signature-256"] = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)),
        };

        var receiver = runtime.Services.GetServices<IWebhookReceiver>().OfType<GitHubHookReceiver>().FirstOrDefault()
            ?? ActivatorUtilities.CreateInstance<GitHubHookReceiver>(runtime.Services);
        var outcome = await receiver.ReceiveAsync(new WebhookDelivery("github", hook, $"/hooks/github/{hook}", body, headers), ct).ConfigureAwait(false);
        await runtime.Idle().ConfigureAwait(false);
        return outcome switch
        {
            WebhookOutcome.Accepted => WebhookDeliveryResult.Accepted,
            WebhookOutcome.Duplicate => WebhookDeliveryResult.Duplicate,
            WebhookOutcome.Ignored => WebhookDeliveryResult.Ignored,
            WebhookOutcome.BadRequest => WebhookDeliveryResult.BadRequest,
            WebhookOutcome.Refused or WebhookOutcome.Unknown => WebhookDeliveryResult.Unauthorized,
            _ => WebhookDeliveryResult.Unavailable,
        };
    }

    Task<long?> IGitHubHookApi.CreateRepositoryHookAsync(string token, GitHubRepository repository, Uri url, string secret, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!AllowRepositoryHooks) { return Task.FromResult<long?>(null); }
            var id = ++_nextHookId;
            _repositoryHooks[id] = ($"{repository.Owner}/{repository.Name}", url, secret);
            return Task.FromResult<long?>(id);
        }
    }

    Task<bool> IGitHubHookApi.UpdateRepositoryHookAsync(string token, GitHubRepository repository, long hookId, Uri url, string secret, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_repositoryHooks.ContainsKey(hookId)) { return Task.FromResult(false); }
            _repositoryHooks[hookId] = ($"{repository.Owner}/{repository.Name}", url, secret);
            return Task.FromResult(true);
        }
    }

    Task IGitHubHookApi.DeleteRepositoryHookAsync(string token, GitHubRepository repository, long hookId, CancellationToken ct)
    {
        lock (_gate) { _repositoryHooks.Remove(hookId); }
        return Task.CompletedTask;
    }

    Task<int> IGitHubHookApi.RedeliverRepositoryHookAsync(string token, GitHubRepository repository, long hookId, DateTimeOffset since, CancellationToken ct)
    {
        lock (_gate) { _redeliveries.Add((hookId, since)); }
        return Task.FromResult(0);
    }

    Task IGitHubHookApi.SetAppHookAsync(string appJwt, Uri url, CancellationToken ct) => Task.CompletedTask;

    Task<int> IGitHubHookApi.RedeliverAppHookAsync(string appJwt, DateTimeOffset since, CancellationToken ct)
    {
        lock (_gate) { _redeliveries.Add((0, since)); }
        return Task.FromResult(0);
    }

    Task<GitHubIssueState> IGitHubRepositorySource.GetIssueAsync(GitHubRepository repository, int number, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.Issues.TryGetValue(number, out var issue))
            {
                return Task.FromResult(issue);
            }
        }
        throw new GitHubUnavailableException($"Issue #{number} was not seeded for {repository.Owner}/{repository.Name}.");
    }

    Task<GitHubIssueSummary[]> IGitHubRepositorySource.ListOpenIssuesAsync(GitHubRepository repository, string? label, string? assignee, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is null) { return Task.FromResult<GitHubIssueSummary[]>([]); }
            var query = repo.Issues.Values.Where(static i => i.IsOpen);
            if (!string.IsNullOrWhiteSpace(label))
            {
                query = query.Where(i => i.Labels.Contains(label, StringComparer.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(assignee))
            {
                query = query.Where(i => i.Assignees.Contains(assignee, StringComparer.OrdinalIgnoreCase));
            }
            return Task.FromResult(query.OrderBy(static i => i.Number).Select(static i => i.ToSummary()).ToArray());
        }
    }

    Task<GitHubIssueState> IGitHubRepositorySource.CreateIssueAsync(GitHubRepository repository, string title, string body, string[]? labels, string[]? assignees, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked($"{repository.Owner}/{repository.Name}");
            var repoSlug = $"{repo.Owner}/{repo.Name}";
            var number = repo.Issues.Count == 0 ? 1 : repo.Issues.Keys.Max() + 1;
            var created = new GitHubIssueState
            {
                RepositoryId = repo.RepositoryId,
                Repository = repoSlug,
                Number = number,
                Title = title,
                Body = body,
                FencedBody = GitHubIssueState.FenceUntrustedBody(repoSlug, repo.RepositoryId, number, "intochat", title, body),
                Url = $"https://github.com/{repoSlug}/issues/{number}",
                IsOpen = true,
                Author = "intochat",
                Labels = labels ?? [],
                Assignees = assignees ?? [],
                CreatedAt = now,
                UpdatedAt = now,
                ObservedAt = now,
                Revision = $"rev-{number}",
            };
            repo.Issues[number] = created;
            return Task.FromResult(created);
        }
    }

    Task<GitHubComment> IGitHubRepositorySource.CommentOnIssueAsync(GitHubRepository repository, int issueNumber, string body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var id = ++_nextCommentId;
            var repoSlug = $"{repository.Owner}/{repository.Name}";
            var url = $"https://github.com/{repoSlug}/issues/{issueNumber}#issuecomment-{id}";
            var comment = new GitHubComment(
                id,
                "intochat",
                body,
                GitHubIssueState.FenceUntrustedComment(repoSlug, repository.RepositoryId, issueNumber, id, "intochat", body),
                url,
                now);
            _issueComments.Add(new RecordedIssueComment(repoSlug, issueNumber, body, [], string.Empty));
            if (FindRepositoryLocked(repository) is { } repo && repo.Issues.TryGetValue(issueNumber, out var existing))
            {
                repo.Issues[issueNumber] = existing with
                {
                    Comments = [.. existing.Comments, comment],
                    CommentCount = existing.CommentCount + 1,
                    UpdatedAt = now,
                };
            }
            return Task.FromResult(comment);
        }
    }

    Task<GitHubIssueState> IGitHubRepositorySource.EditIssueAsync(GitHubRepository repository, int issueNumber, string? title, string? body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository)
                ?? throw new GitHubUnavailableException($"Repository {repository.Owner}/{repository.Name} was not seeded.");
            if (!repo.Issues.TryGetValue(issueNumber, out var existing))
            {
                throw new GitHubUnavailableException($"Issue #{issueNumber} was not seeded.");
            }
            var nextTitle = title ?? existing.Title;
            var nextBody = body ?? existing.Body;
            var updated = existing with
            {
                Title = nextTitle,
                Body = nextBody,
                FencedBody = GitHubIssueState.FenceUntrustedBody(existing.Repository, existing.RepositoryId, issueNumber, existing.Author, nextTitle, nextBody),
                UpdatedAt = now,
            };
            repo.Issues[issueNumber] = updated;
            return Task.FromResult(updated);
        }
    }

    Task<string[]> IGitHubRepositorySource.AddIssueLabelsAsync(GitHubRepository repository, int issueNumber, string[] labels, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.Issues.TryGetValue(issueNumber, out var existing))
            {
                var next = existing.Labels.Concat(labels).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                repo.Issues[issueNumber] = existing with { Labels = next };
                return Task.FromResult(next);
            }
            return Task.FromResult(labels);
        }
    }

    Task<string[]> IGitHubRepositorySource.RemoveIssueLabelAsync(GitHubRepository repository, int issueNumber, string label, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.Issues.TryGetValue(issueNumber, out var existing))
            {
                var next = existing.Labels.Where(l => !string.Equals(l, label, StringComparison.OrdinalIgnoreCase)).ToArray();
                repo.Issues[issueNumber] = existing with { Labels = next };
                return Task.FromResult(next);
            }
            return Task.FromResult<string[]>([]);
        }
    }

    Task<string[]> IGitHubRepositorySource.AssignIssueAsync(GitHubRepository repository, int issueNumber, string[] logins, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.Issues.TryGetValue(issueNumber, out var existing))
            {
                var next = existing.Assignees.Concat(logins).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                repo.Issues[issueNumber] = existing with { Assignees = next };
                return Task.FromResult(next);
            }
            return Task.FromResult(logins);
        }
    }

    Task<GitHubIssueState> IGitHubRepositorySource.SetIssueOpenStateAsync(GitHubRepository repository, int issueNumber, bool open, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository)
                ?? throw new GitHubUnavailableException($"Repository {repository.Owner}/{repository.Name} was not seeded.");
            if (!repo.Issues.TryGetValue(issueNumber, out var existing))
            {
                throw new GitHubUnavailableException($"Issue #{issueNumber} was not seeded.");
            }
            var updated = existing with { IsOpen = open, UpdatedAt = DateTimeOffset.UtcNow };
            repo.Issues[issueNumber] = updated;
            return Task.FromResult(updated);
        }
    }

    Task<GitHubPrState> IGitHubRepositorySource.GetPullRequestAsync(GitHubRepository repository, int number, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.PullRequests.TryGetValue(number, out var pr))
            {
                return Task.FromResult(pr);
            }
        }
        throw new GitHubUnavailableException($"Pull request #{number} was not seeded for {repository.Owner}/{repository.Name}.");
    }

    Task<GitHubPrSummary[]> IGitHubRepositorySource.ListOpenPullRequestsAsync(GitHubRepository repository, string? baseBranch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is null)
            {
                return Task.FromResult<GitHubPrSummary[]>([]);
            }
            var query = repo.PullRequests.Values.Where(static pr => pr.IsOpen);
            if (!string.IsNullOrWhiteSpace(baseBranch))
            {
                query = query.Where(pr => string.Equals(pr.BaseBranch, baseBranch, StringComparison.Ordinal));
            }
            return Task.FromResult(query.OrderBy(static pr => pr.Number).Select(static pr => pr.ToSummary()).ToArray());
        }
    }

    Task<string> IGitHubRepositorySource.GetPullRequestDiffAsync(GitHubRepository repository, GitHubPrState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.PullRequestDiffs.TryGetValue(state.Number, out var seededDiff))
            {
                return Task.FromResult(seededDiff);
            }
            return Task.FromResult(string.Empty);
        }
    }

    Task IGitHubRepositorySource.PushBranchAsync(GitHubRepository repository, string branch, string expectedCommitSha, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _pushedBranches.Add((branch, expectedCommitSha));
        }
        return Task.CompletedTask;
    }

    Task<GitHubPrState> IGitHubRepositorySource.CreatePullRequestAsync(GitHubRepository repository, string title, string head, string baseBranch, string body, bool draft, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked($"{repository.Owner}/{repository.Name}");
            var repoSlug = $"{repo.Owner}/{repo.Name}";
            var number = repo.PullRequests.Count == 0 ? 1 : repo.PullRequests.Keys.Max() + 1;
            var sha = new string('a', 40);
            var created = new GitHubPrState
            {
                RepositoryId = repo.RepositoryId,
                Repository = repoSlug,
                Number = number,
                Title = title,
                Body = body,
                FencedBody = GitHubPrState.FenceUntrustedBody(repoSlug, repo.RepositoryId, number, "intochat", title, body),
                Url = $"https://github.com/{repoSlug}/pull/{number}",
                IsOpen = true,
                IsDraft = draft,
                HeadBranch = head,
                BaseBranch = baseBranch,
                HeadSha = sha,
                BaseSha = new string('0', 40),
                CiSha = sha,
                ChecksComplete = true,
                CreatedAt = now,
                UpdatedAt = now,
                ObservedAt = now,
                Revision = $"pr-{number}-{sha[..8]}",
            };
            repo.PullRequests[number] = created;
            _createdPullRequests.Add(created);
            return Task.FromResult(created);
        }
    }

    Task<GitHubComment> IGitHubRepositorySource.CommentOnPullRequestAsync(GitHubRepository repository, int prNumber, string body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var id = ++_nextCommentId;
            var repoSlug = $"{repository.Owner}/{repository.Name}";
            var url = $"https://github.com/{repoSlug}/pull/{prNumber}#issuecomment-{id}";
            return Task.FromResult(new GitHubComment(
                id,
                "intochat",
                body,
                GitHubIssueState.FenceUntrustedComment(repoSlug, repository.RepositoryId, prNumber, id, "intochat", body),
                url,
                now));
        }
    }

    Task<GitHubComment> IGitHubRepositorySource.ReplyToReviewCommentAsync(GitHubRepository repository, int prNumber, long commentId, string body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var id = ++_nextCommentId;
            var repoSlug = $"{repository.Owner}/{repository.Name}";
            var url = $"https://github.com/{repoSlug}/pull/{prNumber}#discussion_r{id}";
            return Task.FromResult(new GitHubComment(
                id,
                "intochat",
                body,
                GitHubIssueState.FenceUntrustedComment(repoSlug, repository.RepositoryId, prNumber, id, "intochat", body),
                url,
                now));
        }
    }

    Task<GitHubReview> IGitHubRepositorySource.SubmitReviewAsync(
        GitHubRepository repository,
        int prNumber,
        string headSha,
        GitHubReviewVerdict verdict,
        string body,
        GitHubInlineComment[]? comments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var id = ++_nextReviewId;
            var repoSlug = $"{repository.Owner}/{repository.Name}";
            var review = new GitHubReview(
                id,
                "intochat",
                verdict,
                body,
                GitHubPrState.FenceUntrustedReview(repoSlug, repository.RepositoryId, prNumber, id, "intochat", body),
                headSha,
                now,
                $"https://github.com/{repoSlug}/pull/{prNumber}#pullrequestreview-{id}");
            _submittedReviews.Add(review);
            if (FindRepositoryLocked(repository) is { } repo && repo.PullRequests.TryGetValue(prNumber, out var pr))
            {
                repo.PullRequests[prNumber] = pr with { Reviews = [.. pr.Reviews, review] };
            }
            if (LoseReviewResponses > 0)
            {
                LoseReviewResponses--;
                throw new IOException("The review was posted, but the connection closed before GitHub's answer arrived.");
            }
            return Task.FromResult(review);
        }
    }

    Task IGitHubRepositorySource.MarkPullRequestReadyForReviewAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.PullRequests.TryGetValue(prNumber, out var pr))
            {
                repo.PullRequests[prNumber] = pr with { IsDraft = false, UpdatedAt = DateTimeOffset.UtcNow };
            }
        }
        return Task.CompletedTask;
    }

    Task<string> IGitHubRepositorySource.MergePullRequestAsync(GitHubRepository repository, int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var mergeSha = new string('f', 40);
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.PullRequests.TryGetValue(prNumber, out var pr))
            {
                repo.PullRequests[prNumber] = pr with { IsOpen = false, Merged = true, MergeSha = mergeSha, UpdatedAt = DateTimeOffset.UtcNow };
            }
        }
        return Task.FromResult(mergeSha);
    }

    Task IGitHubRepositorySource.ClosePullRequestAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var repo = FindRepositoryLocked(repository);
            if (repo is not null && repo.PullRequests.TryGetValue(prNumber, out var pr))
            {
                repo.PullRequests[prNumber] = pr with { IsOpen = false, UpdatedAt = DateTimeOffset.UtcNow };
            }
        }
        return Task.CompletedTask;
    }

    Task<GitHubRepository> IGitHubUserAccess.ResolveAsync(string userToken, long appId, string repositoryUrl, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (owner, name) = GitHubUserAccess.ParseTarget(repositoryUrl);
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked($"{owner}/{name}");
            return Task.FromResult(new GitHubRepository(string.Empty, appId, repo.InstallationId, repo.RepositoryId, repo.Owner, repo.Name, "app"));
        }
    }

    Task<GitHubRepository> IGitHubUserAccess.ResolvePersonalAccessTokenAsync(string personalAccessToken, string repositoryTarget, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (owner, name) = GitHubUserAccess.ParseTarget(repositoryTarget);
        lock (_gate)
        {
            var repo = EnsureRepositoryLocked($"{owner}/{name}");
            return Task.FromResult(new GitHubRepository(string.Empty, 0, 0, repo.RepositoryId, repo.Owner, repo.Name, "pat"));
        }
    }

    Task IGitHubInstallationVerifier.VerifyAsync(GitHubRepository repository, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    void IGitHubInstallationVerifier.Forget(string connectionKey)
    {
    }

    IIntegrationHandle IModuleIntegrations<GitHubModule>.Get(string integrationId)
        => new FakeIntegrationHandle(this, integrationId);

    private SeededRepository EnsureRepositoryLocked(string slug)
    {
        var (owner, name) = ParseSlug(slug);
        var key = $"{owner}/{name}";
        if (!_repositories.TryGetValue(key, out var repo))
        {
            repo = new SeededRepository(owner, name, ++_nextRepositoryId, ++_nextInstallationId);
            _repositories[key] = repo;
        }
        return repo;
    }

    private SeededRepository? FindRepositoryLocked(GitHubRepository repository)
    {
        var key = $"{repository.Owner}/{repository.Name}";
        if (_repositories.TryGetValue(key, out var byName))
        {
            return byName;
        }
        return _repositories.Values.FirstOrDefault(r => r.RepositoryId == repository.RepositoryId);
    }

    private static (string Owner, string Name) ParseSlug(string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        var parts = slug.Trim().Trim('/').Split('/');
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
        {
            throw new ArgumentException($"Repository slug '{slug}' must have the form 'owner/name'.", nameof(slug));
        }
        return (parts[0], parts[1]);
    }

    private sealed class SeededRepository(string owner, string name, long repositoryId, long installationId)
    {
        public string Owner { get; } = owner;
        public string Name { get; } = name;
        public long RepositoryId { get; set; } = repositoryId;
        public long InstallationId { get; set; } = installationId;
        public Dictionary<int, GitHubIssueState> Issues { get; } = [];
        public Dictionary<int, GitHubPrState> PullRequests { get; } = [];
        public Dictionary<int, string> PullRequestDiffs { get; } = [];
    }

    private sealed record RecordedIssueComment(string Repository, int IssueNumber, string Body, string[] Labels, string RequestId);

    private sealed class FakeIntegrationHandle(FakeGitHub owner, string integrationId) : IIntegrationHandle
    {
        public string IntegrationId { get; } = integrationId;

        public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long appId;
            lock (owner._gate)
            {
                appId = owner._appId;
            }
            return Task.FromResult(new IntegrationSnapshot
            {
                IntegrationId = IntegrationId,
                Status = IntegrationStatus.Ready,
                Settings = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["AppId"] = appId.ToString(CultureInfo.InvariantCulture),
                },
            });
        }

        public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (owner._gate)
            {
                if (string.Equals(field, "WebhookSecret", StringComparison.Ordinal))
                {
                    return Task.FromResult(owner._webhookSecret);
                }
            }
            throw new KeyNotFoundException($"Secret field '{field}' is not configured in FakeGitHub.");
        }

        public async Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
        {
            var snapshot = await ReadAsync(cancellationToken).ConfigureAwait(false);
            string secret;
            lock (owner._gate)
            {
                secret = owner._webhookSecret;
            }
            return new ReleasedIntegration
            {
                Snapshot = snapshot,
                Values = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["WebhookSecret"] = secret,
                },
            };
        }
    }
}
