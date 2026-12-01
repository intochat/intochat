using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Notifications;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.Sdk;
using Xunit;

namespace IntoChat.OS.Apps.Tests.Unit.Ino;

// What Ino tells the person about their GitHub and Linear connections under each policy: "important" keeps what needs them
// (failed CI, review requests and reviews, assignments, new issues, reply drafts, Linear comments); "all" adds the rest.
public sealed class InoNoticesFacts
{
    [Fact]
    public void ImportantKeepsWhatNeedsThePersonAndAllAddsTheRest()
    {
        var failed = Pr(PullRequestKind.ChecksChanged) with { CiStatus = "failure" };
        var notice = InoNotices.ForPullRequest(failed, Important: true);
        Assert.NotNull(notice);
        Assert.Equal("CI failed on intochat/os#7", notice!.Title);
        Assert.Equal(NotificationPriority.High, notice.Priority);
        Assert.Equal("https://github.com/intochat/os/pull/7", notice.Url);

        Assert.Null(InoNotices.ForPullRequest(failed with { CiStatus = "success" }, Important: true));
        Assert.NotNull(InoNotices.ForPullRequest(failed with { CiStatus = "success" }, Important: false));

        Assert.Equal("Review requested on intochat/os#7 from me", InoNotices.ForPullRequest(Pr(PullRequestKind.ReviewRequested) with { RequestedReviewer = "me" }, true)!.Title);
        Assert.Equal("rev requested changes on intochat/os#7",
            InoNotices.ForPullRequest(Pr(PullRequestKind.Reviewed) with { ReviewState = "changes_requested", CommentAuthor = "rev" }, true)!.Title);
        Assert.Null(InoNotices.ForPullRequest(Pr(PullRequestKind.Commented), Important: true));
        Assert.NotNull(InoNotices.ForPullRequest(Pr(PullRequestKind.Commented), Important: false));
        Assert.Null(InoNotices.ForPullRequest(Pr(PullRequestKind.Updated), Important: false));

        Assert.Equal("Issue intochat/os#3 assigned to me", InoNotices.ForIssue(new IssueChanged(3, "assigned", "v", "s", "Crash", "", "me", null, "intochat/os"), true)!.Title);
        Assert.NotNull(InoNotices.ForIssue(new IssueChanged(3, "opened", "v", "s", Repository: "intochat/os"), true));
        Assert.Null(InoNotices.ForIssue(new IssueChanged(3, "edited", "v", "s"), false));

        Assert.Equal(NotificationPriority.High, InoNotices.ForDraft(new IssueReplyDrafted(3, "p-1", "s", "intochat/os")).Priority);

        Assert.NotNull(InoNotices.ForLinearIssue(new LinearIssueChanged("i", "ENG-1", "create", "1", "s"), true));
        Assert.Null(InoNotices.ForLinearIssue(new LinearIssueChanged("i", "ENG-1", "update", "2", "s"), true));
        Assert.Equal("ENG-1 updated · Done", InoNotices.ForLinearIssue(new LinearIssueChanged("i", "ENG-1", "update", "2", "s", State: "Done"), false)!.Title);
        Assert.Equal("Bob commented on ENG-1", InoNotices.ForLinearComment(new LinearCommentAdded("c", "i", "ENG-1", "Bob", "s")).Title);
    }

    [Fact]
    public void EachNoticeDedupesOnItsSubjectKindAndVersion()
    {
        var first = InoNotices.ForPullRequest(Pr(PullRequestKind.ReviewRequested), true)!;
        var again = InoNotices.ForPullRequest(Pr(PullRequestKind.ReviewRequested), true)!;
        var later = InoNotices.ForPullRequest(Pr(PullRequestKind.ReviewRequested) with { Version = "v2" }, true)!;
        Assert.Equal(first.DedupeKey, again.DedupeKey);
        Assert.NotEqual(first.DedupeKey, later.DedupeKey);
    }

    // The follower hears a GitHub connection's signal and the inbox shows the notice; a second copy of it adds nothing.
    [Fact]
    public async Task TheFollowerPutsAnImportantNoticeInTheInboxOnce()
    {
        var brain = new BrainId("notices");
        await using var os = TestOS.Local();
        os.Register<InoNotices>().Register<NotificationsNeuron>().Register<FakeConnection>();
        using var inside = os.Edge.Enter(os.Edge.Module("github", brain));

        // Nothing starts the follower: the kernel wakes it on the first signal a GitHub connection (an IRepository) journals.
        var connection = os.Get<IFakeConnection>(new NeuronId(brain, "test.fake-connection", "connection/github/main"));
        await connection.Say(new IssueChanged(3, "assigned", "v1", "github:1:issue:3", "Crash", "https://github.com/intochat/os/issues/3", "me", null, "intochat/os"));
        await connection.Say(new IssueChanged(3, "assigned", "v1", "github:1:issue:3", "Crash", "https://github.com/intochat/os/issues/3", "me", null, "intochat/os"));
        await os.Idle();

        var items = await os.Get<INotificationsInbox>(INotificationsInbox.Key(brain.Value)).ListAsync(10, cancellationToken: TestContext.Current.CancellationToken);
        var notice = Assert.Single(items);
        Assert.Equal("Issue intochat/os#3 assigned to me", notice.Title);
        Assert.Equal("https://github.com/intochat/os/issues/3", notice.ActionUrl);
    }

    [DigitalBrain.Contracts.NeuronAlias("test.fake-connection"), DigitalBrain.Contracts.DefaultNeuronType("test.fake-connection")]
    public interface IFakeConnection
    {
        Task Say(IssueChanged changed);
    }

    public sealed record FakeConnectionState { public int Said { get; init; } }

    [Neuron("test.fake-connection")]
    public sealed class FakeConnection : Neuron<FakeConnectionState>, IFakeConnection, IRepository
    {
        public Task Say(IssueChanged changed) => Save(State with { Said = State.Said + 1 }, changed);
        public Task<RepositoryView> Refresh(RefreshRepository request) => throw new NotSupportedException();
        public Task<RepositoryView> Read() => throw new NotSupportedException();
        public Task<PullRequestRead> ReadPullRequest(ReadPullRequest query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PullRequestsRead> ReadPullRequests() => throw new NotSupportedException();
        public Task<ReviewEvidenceRead> ReadReviewEvidence(ReadReviewEvidence query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RequiredChecksRead> ReadRequiredChecks(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task PushBranch(PushBranchRequest request) => throw new NotSupportedException();
        public Task<PullRequestView> CreatePullRequest(CreatePullRequest request) => throw new NotSupportedException();
        public Task ReplyToReviewComment(ReplyReviewComment request) => throw new NotSupportedException();
        public Task MergePullRequest(MergePullRequest request) => throw new NotSupportedException();
    }

    private static PullRequestChanged Pr(PullRequestKind kind) => new(7, "v1", "github:1:7", Kind: kind, Title: "Fix login",
        Url: "https://github.com/intochat/os/pull/7", Repository: "intochat/os");
}
