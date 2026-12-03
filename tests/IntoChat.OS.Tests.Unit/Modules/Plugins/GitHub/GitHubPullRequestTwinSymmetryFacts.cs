using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Tests.Unit;

public sealed class GitHubPullRequestTwinSymmetryFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MarkReadyForReview_OutboundAndInboundWebhook_EmitSymmetricSignalFromPrTwin()
    {
        var now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        var state = new FakeGitHubState { FixedNow = now };
        await using var services = new ServiceCollection()
            .AddSingleton(state)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<GitHubRepoNeuron>();
        os.Register<GitHubIssueNeuron>();
        os.Register<GitHubPullRequestNeuron>();
        os.Register<GitHubRepositoryIndex>();
        os.Register<FakeGitHubInbound>();

        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var readyStream = os.Brain.On<GitHubPrReadyForReview>(ct: streamCts.Token).GetAsyncEnumerator(streamCts.Token);

        // 1. Outbound MarkReadyForReview emits GitHubPrReadyForReview from github.pr.
        BrainEvent<GitHubPrReadyForReview> outboundEvent;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            var repo = os.Brain.Get<IGitHubRepo>("intochat/os");
            _ = await repo.CreatePullRequest("Draft PR", "feat/draft", "main", "WIP", draft: true, ct: Ct);

            var pr = os.Brain.Get<IGitHubPullRequest>("intochat/os#7");
            Assert.True((await pr.State(Ct)).IsDraft);

            await pr.MarkReadyForReview(Ct);
            Assert.False((await pr.State(Ct)).IsDraft);
            Assert.True(await readyStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            outboundEvent = readyStream.Current;
        }

        var expectedPrId = new NeuronId(OwnerBrain, "github.pr", "intochat/os#7");
        Assert.Equal(expectedPrId, outboundEvent.Publisher);
        Assert.Equal("intochat/os", outboundEvent.Signal.Repository);
        Assert.Equal(7, outboundEvent.Signal.Number);
        Assert.Equal("head-sha-7", outboundEvent.Signal.HeadSha);
        Assert.Equal("Draft PR", outboundEvent.Signal.Title);
        Assert.Equal("https://github.com/intochat/os/pull/7", outboundEvent.Signal.Url);
        Assert.Equal(GitHubTwinEvents.PrReady(7, "head-sha-7"), outboundEvent.Signal.EventId);

        // 2. Echoing ready_for_review webhook for PR #7 must deduplicate without emitting a second signal.
        using (os.Edge.Enter(os.Edge.Module(GitHubModule.ManifestName, OwnerBrain)))
        {
            var prSync = os.Brain.Get<IGitHubPullRequestSync>("intochat/os#7");
            var readySnapshot = (await os.Brain.Get<IGitHubPullRequest>("intochat/os#7").State(Ct)) with { IsDraft = false };
            await prSync.ApplyInbound(
                readySnapshot,
                GitHubTwinEvents.PrReady(7, "head-sha-7"),
                "ready_for_review",
                "owner",
                review: null,
                comment: null,
                requestedReviewer: null,
                ct: Ct);

            var duplicateNext = readyStream.MoveNextAsync().AsTask();
            await os.Idle();
            Assert.False(duplicateNext.IsCompleted);
            await streamCts.CancelAsync();
            try
            {
                await duplicateNext;
            }
            catch (OperationCanceledException)
            {
                // Expected cancellation when shutting down stream probe.
            }
        }

        // 3. Inbound webhook classification + ApplyInbound for ready_for_review on PR #8 emits the exact same signal from github.pr.
        using var payload = JsonDocument.Parse("""
            {
              "action": "ready_for_review",
              "number": 8,
              "sender": { "login": "octocat" },
              "installation": { "id": 1 },
              "repository": { "id": 1001, "name": "os", "owner": { "login": "intochat" } },
              "pull_request": { "number": 8, "draft": false }
            }
            """);
        var coords = new GitHubRepository(GitHubTwinSupport.DefaultConnectionKey, 1, 1, 1001, "intochat", "os");
        var classified = GitHubWebhookHandler.Classify(coords, payload.RootElement, "pull_request");
        Assert.Null(classified.Failure);
        Assert.Equal(8, classified.Number);
        var repoEvent = GitHubWebhookHandler.ToEvent("del-ready-8", classified, payload.RootElement, "hash", 1, 1001, 1);
        Assert.Equal("ready_for_review", repoEvent.Action);
        Assert.Equal("octocat", repoEvent.Actor);

        await using var inboundReadyStream = os.Brain.On<GitHubPrReadyForReview>(ct: Ct).GetAsyncEnumerator(Ct);
        var nextInboundReady = inboundReadyStream.MoveNextAsync().AsTask();
        using (os.Edge.Enter(os.Edge.Module(GitHubModule.ManifestName, OwnerBrain)))
        {
            var prSync8 = os.Brain.Get<IGitHubPullRequestSync>("intochat/os#8");
            var inboundSnapshot = new GitHubPrState
            {
                RepositoryId = 1001,
                Repository = "intochat/os",
                Number = 8,
                Title = "Draft PR 8",
                Body = "WIP",
                FencedBody = "WIP",
                Url = "https://github.com/intochat/os/pull/8",
                IsOpen = true,
                IsDraft = false,
                Author = "octocat",
                HeadBranch = "feat/8",
                BaseBranch = "main",
                HeadSha = "head-sha-8",
                BaseSha = "base-sha-8",
                CreatedAt = now,
                UpdatedAt = now,
                ObservedAt = now,
                Revision = "rev-pr-8",
            };
            await prSync8.ApplyInbound(
                inboundSnapshot,
                GitHubTwinEvents.PrReady(8, "head-sha-8"),
                repoEvent.Action!,
                repoEvent.Actor!,
                review: null,
                comment: null,
                requestedReviewer: null,
                ct: Ct);

            Assert.True(await nextInboundReady.WaitAsync(Ct));
            var inboundEvent = inboundReadyStream.Current;
            Assert.Equal(new NeuronId(OwnerBrain, "github.pr", "intochat/os#8"), inboundEvent.Publisher);
            Assert.Equal("intochat/os", inboundEvent.Signal.Repository);
            Assert.Equal(8, inboundEvent.Signal.Number);
            Assert.Equal("head-sha-8", inboundEvent.Signal.HeadSha);
            Assert.Equal("Draft PR 8", inboundEvent.Signal.Title);
            Assert.Equal("https://github.com/intochat/os/pull/8", inboundEvent.Signal.Url);
            Assert.Equal("octocat", inboundEvent.Signal.Actor);
            Assert.Equal(GitHubTwinEvents.PrReady(8, "head-sha-8"), inboundEvent.Signal.EventId);
        }
    }

    [Fact]
    public async Task PrCommentAndClose_OutboundAndInboundWebhook_EmitSymmetricSignalsFromPrTwin()
    {
        var now = new DateTimeOffset(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);
        var state = new FakeGitHubState { FixedNow = now };
        await using var services = new ServiceCollection()
            .AddSingleton(state)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<GitHubRepoNeuron>();
        os.Register<GitHubIssueNeuron>();
        os.Register<GitHubPullRequestNeuron>();
        os.Register<GitHubRepositoryIndex>();
        os.Register<FakeGitHubInbound>();

        await using var commentStream = os.Brain.On<GitHubIssueCommented>(ct: Ct).GetAsyncEnumerator(Ct);
        await using var closeStream = os.Brain.On<GitHubPrClosed>(ct: Ct).GetAsyncEnumerator(Ct);
        var nextComment = commentStream.MoveNextAsync().AsTask();
        var nextClose = closeStream.MoveNextAsync().AsTask();

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            var repo = os.Brain.Get<IGitHubRepo>("intochat/os");
            _ = await repo.CreatePullRequest("Close and comment symmetry", "feat/close", "main", "Body", draft: false, ct: Ct);

            var pr = os.Brain.Get<IGitHubPullRequest>("intochat/os#7");
            var comment = await pr.Comment("Outbound PR comment", Ct);
            Assert.True(await nextComment.WaitAsync(Ct));
            var outboundCommentEvent = commentStream.Current;
            Assert.Equal(new NeuronId(OwnerBrain, "github.pr", "intochat/os#7"), outboundCommentEvent.Publisher);
            Assert.Equal(comment.Id, outboundCommentEvent.Signal.CommentId);

            nextComment = commentStream.MoveNextAsync().AsTask();
            await pr.ReplyToReviewComment(comment.Id, "Outbound review reply", Ct);
            Assert.True(await nextComment.WaitAsync(Ct));
            var outboundReplyEvent = commentStream.Current;
            Assert.Equal(new NeuronId(OwnerBrain, "github.pr", "intochat/os#7"), outboundReplyEvent.Publisher);
            Assert.True(outboundReplyEvent.Signal.CommentId > comment.Id);

            await pr.Close(Ct);
            Assert.False((await pr.State(Ct)).IsOpen);
            Assert.True(await nextClose.WaitAsync(Ct));
            var outboundCloseEvent = closeStream.Current;
            Assert.Equal(new NeuronId(OwnerBrain, "github.pr", "intochat/os#7"), outboundCloseEvent.Publisher);
            Assert.Equal(7, outboundCloseEvent.Signal.Number);
            Assert.Equal(GitHubTwinEvents.PrClosed(7), outboundCloseEvent.Signal.EventId);
        }

        // Verify issue_comment on a PR is reclassified to pull_request_comment and emits GitHubIssueCommented from github.pr.
        using var commentPayload = JsonDocument.Parse("""
            {
              "action": "created",
              "sender": { "login": "octocat" },
              "installation": { "id": 1 },
              "repository": { "id": 1001, "name": "os", "owner": { "login": "intochat" } },
              "issue": { "number": 7, "pull_request": { "url": "https://api.github.com/repos/intochat/os/pulls/7" } },
              "comment": { "id": 6001, "body": "Inbound PR comment", "html_url": "https://github.com/intochat/os/pull/7#issuecomment-6001", "user": { "login": "octocat" } }
            }
            """);
        var coords = new GitHubRepository(GitHubTwinSupport.DefaultConnectionKey, 1, 1, 1001, "intochat", "os");
        var classifiedComment = GitHubWebhookHandler.Classify(coords, commentPayload.RootElement, "issue_comment");
        Assert.Equal(GitHubWebhookHandler.PullRequestCommentEvent, classifiedComment.Event);
        Assert.Equal(7, classifiedComment.Number);

        using (os.Edge.Enter(os.Edge.Module(GitHubModule.ManifestName, OwnerBrain)))
        {
            nextComment = commentStream.MoveNextAsync().AsTask();
            var prSync = os.Brain.Get<IGitHubPullRequestSync>("intochat/os#7");
            var snapshot = await os.Brain.Get<IGitHubPullRequest>("intochat/os#7").State(Ct);
            var inboundComment = new GitHubComment(6001, "octocat", "Inbound PR comment", "Inbound PR comment", "https://github.com/intochat/os/pull/7#issuecomment-6001", now);
            await prSync.ApplyInbound(
                snapshot,
                GitHubTwinEvents.PrCommented(6001),
                "commented",
                "octocat",
                review: null,
                comment: inboundComment,
                requestedReviewer: null,
                ct: Ct);

            Assert.True(await nextComment.WaitAsync(Ct));
            var inboundCommentEvent = commentStream.Current;
            Assert.Equal(new NeuronId(OwnerBrain, "github.pr", "intochat/os#7"), inboundCommentEvent.Publisher);
            Assert.Equal(6001, inboundCommentEvent.Signal.CommentId);

            // Unmerged pull_request.closed on PR #8 emits GitHubPrClosed from github.pr.
            nextClose = closeStream.MoveNextAsync().AsTask();
            var prSync8 = os.Brain.Get<IGitHubPullRequestSync>("intochat/os#8");
            var closedSnapshot = snapshot with { Number = 8, Url = "https://github.com/intochat/os/pull/8", IsOpen = false, Merged = false };
            await prSync8.ApplyInbound(
                closedSnapshot,
                GitHubTwinEvents.PrClosed(8),
                "closed",
                "octocat",
                review: null,
                comment: null,
                requestedReviewer: null,
                ct: Ct);

            Assert.True(await nextClose.WaitAsync(Ct));
            var inboundCloseEvent = closeStream.Current;
            Assert.Equal(new NeuronId(OwnerBrain, "github.pr", "intochat/os#8"), inboundCloseEvent.Publisher);
            Assert.Equal(8, inboundCloseEvent.Signal.Number);
            Assert.Equal("octocat", inboundCloseEvent.Signal.Actor);
        }
    }

    [Fact]
    public void ParseDirectConnectPayload_ParsesTokenAndTargetWithoutRetiredWebhookSecret()
    {
        var jsonPayload = GitHubRepositoryNeuron.ParseDirectConnectPayload("""{"token":"github_pat_abc","repo":"intochat/os","webhookSecret":"retired-secret"}""");
        Assert.Equal(("github_pat_abc", "intochat/os"), jsonPayload);

        var pipePayload = GitHubRepositoryNeuron.ParseDirectConnectPayload("intochat/os|github_pat_xyz");
        Assert.Equal(("github_pat_xyz", "intochat/os"), pipePayload);

        var rawPayload = GitHubRepositoryNeuron.ParseDirectConnectPayload("github_pat_only");
        Assert.Equal(("github_pat_only", null), rawPayload);
    }

    private sealed class FakeGitHubState
    {
        public ConcurrentDictionary<int, GitHubPrState> PullRequests { get; } = new();
        public DateTimeOffset FixedNow { get; init; } = DateTimeOffset.UtcNow;
        private long _nextCommentId = 5000;

        public long NextCommentId() => Interlocked.Increment(ref _nextCommentId);
    }

    [Neuron("github")]
    private sealed class FakeGitHubInbound(FakeGitHubState state) : Neuron, IGitHubInbound
    {
        public Task<GitHubRepository?> Coordinates()
            => Task.FromResult<GitHubRepository?>(new GitHubRepository(GitHubTwinSupport.DefaultConnectionKey, 1, 1, 1001, "intochat", "os"));

        public Task<WebhookOutcome> AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RefreshHook(bool force) => Task.CompletedTask;
        public Task<bool> RebindMcp() => Task.FromResult(false);
        public Task Revoke(string reason) => Task.CompletedTask;
        public Task<string> ExecuteGetDefaultBranch(CancellationToken ct = default) => Task.FromResult("main");
        public Task<GitHubIssueSummary[]> ExecuteListOpenIssues(string? label, string? assignee, CancellationToken ct = default) => Task.FromResult<GitHubIssueSummary[]>([]);
        public Task<GitHubPrSummary[]> ExecuteListOpenPullRequests(string? baseBranch, CancellationToken ct = default) => Task.FromResult<GitHubPrSummary[]>([]);
        public Task<GitHubIssueState> ExecuteGetIssue(int number, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GitHubIssueState> ExecuteCreateIssue(string title, string body, string[]? labels, string[]? assignees, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GitHubComment> ExecuteCommentOnIssue(int issueNumber, string body, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GitHubIssueState> ExecuteEditIssue(int issueNumber, string? title, string? body, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string[]> ExecuteAddIssueLabels(int issueNumber, string[] labels, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string[]> ExecuteRemoveIssueLabel(int issueNumber, string label, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string[]> ExecuteAssignIssue(int issueNumber, string[] logins, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GitHubIssueState> ExecuteSetIssueOpenState(int issueNumber, bool open, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<GitHubPrState> ExecuteGetPullRequest(int number, CancellationToken ct = default)
            => Task.FromResult(state.PullRequests[number]);

        public Task<GitHubPrState> ExecuteCreatePullRequest(string title, string head, string baseBranch, string body, bool draft, CancellationToken ct = default)
        {
            var pr = new GitHubPrState
            {
                RepositoryId = 1001,
                Repository = "intochat/os",
                Number = 7,
                Title = title,
                Body = body,
                FencedBody = body,
                Url = "https://github.com/intochat/os/pull/7",
                IsOpen = true,
                IsDraft = draft,
                Author = "owner",
                HeadBranch = head,
                BaseBranch = baseBranch,
                HeadSha = "head-sha-7",
                BaseSha = "base-sha-7",
                CreatedAt = state.FixedNow,
                UpdatedAt = state.FixedNow,
                ObservedAt = state.FixedNow,
                Revision = "rev-pr-7",
            };
            state.PullRequests[7] = pr;
            return Task.FromResult(pr);
        }

        public Task ExecutePushBranch(string branch, string expectedCommitSha, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> ExecuteGetPullRequestDiff(GitHubPrState prState, CancellationToken ct = default) => Task.FromResult("diff --git a/x b/x");

        public Task<GitHubComment> ExecuteCommentOnPullRequest(int prNumber, string body, CancellationToken ct = default)
        {
            var id = state.NextCommentId();
            return Task.FromResult(new GitHubComment(id, "owner", body, body, $"https://github.com/intochat/os/pull/{prNumber}#issuecomment-{id}", state.FixedNow));
        }

        public Task<GitHubComment> ExecuteReplyToReviewComment(int prNumber, long commentId, string body, CancellationToken ct = default)
        {
            var id = state.NextCommentId();
            return Task.FromResult(new GitHubComment(id, "owner", body, body, $"https://github.com/intochat/os/pull/{prNumber}#discussion_r{id}", state.FixedNow));
        }

        public Task<GitHubReview> ExecuteSubmitReview(int prNumber, string headSha, GitHubReviewVerdict verdict, string body, GitHubInlineComment[]? comments, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ExecuteMarkPullRequestReadyForReview(int prNumber, CancellationToken ct = default)
        {
            if (state.PullRequests.TryGetValue(prNumber, out var existing))
            {
                state.PullRequests[prNumber] = existing with { IsDraft = false };
            }

            return Task.CompletedTask;
        }

        public Task<string> ExecuteMergePullRequest(int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken ct = default)
            => Task.FromResult("merge-sha-7");

        public Task ExecuteClosePullRequest(int prNumber, CancellationToken ct = default)
        {
            if (state.PullRequests.TryGetValue(prNumber, out var existing))
            {
                state.PullRequests[prNumber] = existing with { IsOpen = false };
            }

            return Task.CompletedTask;
        }
    }
}
