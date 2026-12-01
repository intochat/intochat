using System.Text.Json;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Xunit;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Tests.Unit;

// The webhook events #848 added: reviews, PR comments (conversation and diff), review requests, completed workflow runs and issue
// assignment. Each becomes a PullRequestChanged or IssueChanged carrying what Ino's notices need.
public sealed class GitHubEventCoverageFacts
{
    private const long RepoId = 12345;
    private static readonly GitHubRepository AppRepo = new("b/connection/github/main", 77, 9001, RepoId, "intochat", "os", "app");
    private static readonly DateTimeOffset At = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("pull_request_review", """{"action":"submitted","review":{"state":"CHANGES_REQUESTED","user":{"login":"rev"}},"pull_request":{"number":7}}""", 7)]
    [InlineData("pull_request_review_comment", """{"action":"created","comment":{"user":{"login":"rev"}},"pull_request":{"number":8}}""", 8)]
    [InlineData("pull_request", """{"action":"review_requested","number":9,"requested_reviewer":{"login":"me"}}""", 9)]
    [InlineData("issues", """{"action":"assigned","issue":{"number":10},"assignee":{"login":"me"}}""", 10)]
    [InlineData("workflow_run", """{"action":"completed","workflow_run":{"conclusion":"failure","head_sha":"0123456789abcdef0123456789abcdef01234567","pull_requests":[{"number":11}]}}""", 11)]
    public void NewEventsClassifyToTheirPullRequestOrIssue(string eventName, string fields, int expected)
    {
        using var payload = Payload(fields);
        var classified = GitHubWebhookHandler.Classify(AppRepo, payload.RootElement, eventName);
        Assert.Null(classified.Failure);
        Assert.Equal(expected, classified.Number);
    }

    [Fact]
    public void WorkflowRunWithoutOneLocalPullRequestReconcilesEveryOpenPullRequest()
    {
        using var payload = Payload("""{"action":"completed","workflow_run":{"conclusion":"success","pull_requests":[]}}""");
        var classified = GitHubWebhookHandler.Classify(AppRepo, payload.RootElement, "workflow_run");
        Assert.Null(classified.Failure);
        Assert.Null(classified.Number);

        using var requested = Payload("""{"action":"requested","workflow_run":{}}""");
        Assert.Equal(IntoChat.OS.Host.Webhooks.WebhookOutcome.Ignored, GitHubWebhookHandler.Classify(AppRepo, requested.RootElement, "workflow_run").Failure);
    }

    [Fact]
    public void EventCarriesReviewStateReviewerCommenterConclusionAndAssigneeButNeverCommentText()
    {
        using var review = Payload("""{"action":"submitted","review":{"state":"APPROVED","user":{"login":"rev"},"body":"secret words"},"pull_request":{"number":7,"user":{"login":"author"}}}""");
        var reviewed = GitHubWebhookHandler.ToEvent("d1", GitHubWebhookHandler.Classify(AppRepo, review.RootElement, "pull_request_review"), review.RootElement, "hash", 9001, RepoId, null);
        Assert.Equal("approved", reviewed.ReviewState);
        Assert.Equal("rev", reviewed.CommentAuthor);
        Assert.Equal("author", reviewed.Author);
        Assert.DoesNotContain("secret words", JsonSerializer.Serialize(reviewed), StringComparison.Ordinal);

        using var dismissed = Payload("""{"action":"dismissed","review":{"state":"APPROVED","user":{"login":"rev"}},"pull_request":{"number":7}}""");
        Assert.Equal("dismissed", GitHubWebhookHandler.ToEvent("d2", GitHubWebhookHandler.Classify(AppRepo, dismissed.RootElement, "pull_request_review"), dismissed.RootElement, "h", 9001, RepoId, null).ReviewState);

        using var asked = Payload("""{"action":"review_requested","number":9,"requested_team":{"slug":"core"}}""");
        Assert.Equal("core", GitHubWebhookHandler.ToEvent("d3", GitHubWebhookHandler.Classify(AppRepo, asked.RootElement, "pull_request"), asked.RootElement, "h", 9001, RepoId, null).RequestedReviewer);

        using var prComment = Payload("""{"action":"created","issue":{"number":12,"pull_request":{}},"comment":{"user":{"login":"bob"},"body":"text"}}""");
        var commented = GitHubWebhookHandler.ToEvent("d4", GitHubWebhookHandler.Classify(AppRepo, prComment.RootElement, "issue_comment"), prComment.RootElement, "h", 9001, RepoId, null);
        Assert.Equal(GitHubWebhookHandler.PullRequestCommentEvent, commented.Event);
        Assert.Equal("bob", commented.CommentAuthor);

        using var run = Payload("""{"action":"completed","workflow_run":{"conclusion":"failure","pull_requests":[{"number":11}]}}""");
        Assert.Equal("failure", GitHubWebhookHandler.ToEvent("d5", GitHubWebhookHandler.Classify(AppRepo, run.RootElement, "workflow_run"), run.RootElement, "h", 9001, RepoId, null).Conclusion);

        using var assigned = Payload("""{"action":"assigned","issue":{"number":10},"assignee":{"login":"me"}}""");
        Assert.Equal("me", GitHubWebhookHandler.ToEvent("d6", GitHubWebhookHandler.Classify(AppRepo, assigned.RootElement, "issues"), assigned.RootElement, "h", 9001, RepoId, null).Assignee);
    }

    [Theory]
    [InlineData("pull_request_review", "submitted", PullRequestKind.Reviewed)]
    [InlineData("pull_request_review_comment", "created", PullRequestKind.Commented)]
    [InlineData(GitHubWebhookHandler.PullRequestCommentEvent, "created", PullRequestKind.Commented)]
    [InlineData("pull_request", "review_requested", PullRequestKind.ReviewRequested)]
    public void ADeliveryThatChangesNoRevisionStillAnnouncesItsKind(string eventName, string action, PullRequestKind kind)
    {
        var known = Pr(7, "rev-1", "ci-1");
        var trigger = new RepositoryEvent("d", eventName, action, 7, "abcdef0123456789", 9001, RepoId,
            ReviewState: "changes_requested", RequestedReviewer: "me", CommentAuthor: "rev");

        var reduced = GitHubObservationReducer.ReconcilePullRequests([known], [known with { ObservedAt = At.AddMinutes(1) }], RepoId, trigger, repository: "intochat/os");

        var fact = Assert.Single(reduced.Signals);
        Assert.Equal(kind, fact.Kind);
        Assert.Equal("intochat/os", fact.Repository);
        Assert.Equal("Fix #7", fact.Title);
        Assert.Equal("rev-1:ci-1:abcdef012345", fact.Version);
        Assert.Equal(kind == PullRequestKind.ReviewRequested ? "me" : null, fact.RequestedReviewer);
        Assert.Equal(kind == PullRequestKind.Reviewed ? "changes_requested" : null, fact.ReviewState);
        Assert.Equal(kind is PullRequestKind.Reviewed or PullRequestKind.Commented ? "rev" : null, fact.CommentAuthor);
        Assert.Null(fact.CommentBody);
    }

    [Fact]
    public void ChecksChangedCarriesTheHeadsCiStatus()
    {
        var before = Pr(7, "rev-1", "ci-1");
        var failed = before with
        {
            CiRevision = "ci-2",
            ChecksComplete = true,
            Checks = [new GitHubCheck("build", 1, "check_run", "completed", "failure", before.HeadSha, "1", At)],
        };

        var reduced = GitHubObservationReducer.ReconcilePullRequests([before], [failed], RepoId);
        var fact = Assert.Single(reduced.Signals);
        Assert.Equal(PullRequestKind.ChecksChanged, fact.Kind);
        Assert.Equal("failure", fact.CiStatus);

        var passed = failed with { Checks = [failed.Checks[0] with { Conclusion = "success" }] };
        Assert.Equal("success", GitHubObservationReducer.CiStatusOf(passed));
        Assert.Equal("pending", GitHubObservationReducer.CiStatusOf(passed with { ChecksComplete = false, Checks = [passed.Checks[0] with { State = "in_progress", Conclusion = null }] }));
    }

    [Fact]
    public void AssignmentReachesIssueChangedWithTheAssignee()
    {
        var issue = new IssueSnapshot(10, "Crash", "body", "https://github.com/intochat/os/issues/10", true, "a", [], 0, At, At, At, "r1", RepoId);
        var reduced = GitHubObservationReducer.ApplyIssueEvent([], issue, new RepositoryEvent("d", "issues", "assigned", 10, "h", Assignee: "me"), RepoId, repository: "intochat/os");
        var signal = Assert.Single(reduced.Signals);
        Assert.Equal("assigned", signal.Action);
        Assert.Equal("me", signal.Assignee);
        Assert.Equal("Crash", signal.Title);
        Assert.Equal("intochat/os", signal.Repository);
    }

    private static JsonDocument Payload(string fields)
    {
        using var extra = JsonDocument.Parse(fields);
        var merged = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in extra.RootElement.EnumerateObject()) { merged[property.Name] = property.Value.Clone(); }
        merged["installation"] = JsonSerializer.SerializeToElement(new { id = 9001 });
        merged["repository"] = JsonSerializer.SerializeToElement(new { id = RepoId, name = "os", owner = new { login = "intochat" } });
        return JsonDocument.Parse(JsonSerializer.Serialize(merged));
    }

    private static PullRequestSnapshot Pr(int number, string revision, string ciRevision) => new(
        number, $"Fix #{number}", $"https://github.com/intochat/os/pull/{number}", true, false,
        "0123456789abcdef0123456789abcdef01234567", "1111111111111111111111111111111111111111", null,
        "0123456789abcdef0123456789abcdef01234567", [], true, At, At, revision, ciRevision, RepoId, "main", "author");
}
