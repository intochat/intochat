using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Notifications;
using IntoChat.Sdk;
using Xunit;

namespace IntoChat.OS.Apps.Tests.Unit.Ino;

public sealed class InoNoticesFacts
{
    [Fact]
    public void ImportantKeepsWhatNeedsThePersonAndAllAddsTheRest()
    {
        var failed = new GitHubPrChecksChanged("intochat/os", 7, "sha-1", "failure", Title: "Fix login", Url: "https://github.com/intochat/os/pull/7");
        var notice = InoNotices.ForGitHubPrChecks(failed, important: true);
        Assert.NotNull(notice);
        Assert.Equal("CI failed on intochat/os#7", notice!.Title);
        Assert.Equal(NotificationPriority.High, notice.Priority);
        Assert.Equal("https://github.com/intochat/os/pull/7", notice.Url);

        Assert.Null(InoNotices.ForGitHubPrChecks(failed with { CiStatus = "success" }, important: true));
        Assert.NotNull(InoNotices.ForGitHubPrChecks(failed with { CiStatus = "success" }, important: false));

        var reviewed = new GitHubPrReviewed("intochat/os", 7, 101, GitHubReviewVerdict.RequestChanges, "rev", "sha-1", "Fix login", "https://github.com/intochat/os/pull/7");
        Assert.Equal("rev requested changes on intochat/os#7", InoNotices.ForGitHubPrReviewed(reviewed).Title);

        var openedIssue = new GitHubIssueOpened("intochat/os", 3, "Crash", "https://github.com/intochat/os/issues/3", Author: "octocat", EventId: "ev-1");
        Assert.Equal("New issue: intochat/os#3", InoNotices.ForGitHubIssueOpened(openedIssue).Title);

        Assert.NotNull(InoNotices.ForLinearIssueCreated(new LinearIssueCreated("i", "TEAM-1", "Triage", "1", "s")));
        Assert.Equal("TEAM-1 updated · Done", InoNotices.ForLinearIssueUpdated(new LinearIssueUpdated("i", "TEAM-1", "2", "s", Status: "Done")).Title);
        Assert.Equal("Bob commented on TEAM-1", InoNotices.ForLinearComment(new LinearCommentAdded("c", "i", "TEAM-1", "Bob", "s")).Title);
    }

    [Fact]
    public void EachNoticeDedupesOnItsSubjectKindAndVersion()
    {
        var first = InoNotices.ForGitHubPrChecks(new GitHubPrChecksChanged("intochat/os", 7, "sha-1", "failure"), important: true)!;
        var again = InoNotices.ForGitHubPrChecks(new GitHubPrChecksChanged("intochat/os", 7, "sha-1", "failure"), important: true)!;
        var later = InoNotices.ForGitHubPrChecks(new GitHubPrChecksChanged("intochat/os", 7, "sha-2", "failure"), important: true)!;
        Assert.Equal(first.DedupeKey, again.DedupeKey);
        Assert.NotEqual(first.DedupeKey, later.DedupeKey);
    }

    [Fact]
    public async Task TheFollowerPutsAnImportantNoticeInTheInboxOnce()
    {
        var brain = new BrainId("notices");
        await using var os = TestOS.Local();
        os.Register<InoNotices>().Register<NotificationsNeuron>().Register<FakeIssueTwin>();
        using var inside = os.Edge.Enter(os.Edge.Module("github", brain));

        var issue = os.Get<IFakeIssueTwin>(new NeuronId(brain, "github.issue", "intochat/os#3"));
        var opened = new GitHubIssueOpened("intochat/os", 3, "Crash", "https://github.com/intochat/os/issues/3", "octocat", EventId: "ev-1");
        await issue.Say(opened);
        await issue.Say(opened);
        await os.Idle();

        var items = await os.Get<INotificationsInbox>(INotificationsInbox.Key(brain.Value)).ListAsync(10, cancellationToken: TestContext.Current.CancellationToken);
        var notice = Assert.Single(items);
        Assert.Equal("New issue: intochat/os#3", notice.Title);
        Assert.Equal("https://github.com/intochat/os/issues/3", notice.ActionUrl);
    }

    [DigitalBrain.Contracts.NeuronAlias("test.fake-issue"), DigitalBrain.Contracts.DefaultNeuronType("github.issue")]
    public interface IFakeIssueTwin
    {
        Task Say(GitHubIssueOpened opened);
    }

    public sealed record FakeIssueTwinState { public int Said { get; init; } }

    [Neuron("github.issue")]
    public sealed class FakeIssueTwin : Neuron<FakeIssueTwinState>, IFakeIssueTwin, IGitHubIssue
    {
        public Task Say(GitHubIssueOpened opened) => Save(State with { Said = State.Said + 1 }, opened);
        Task<GitHubIssueState> IGitHubIssue.State(CancellationToken ct) => throw new NotSupportedException();
        public Task<GitHubComment> Comment(string body, CancellationToken ct = default) => throw new NotSupportedException();
        public Task Edit(string? title = null, string? body = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddLabels(string[] labels, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveLabel(string label, CancellationToken ct = default) => throw new NotSupportedException();
        public Task Assign(string[] logins, CancellationToken ct = default) => throw new NotSupportedException();
        public Task Close(CancellationToken ct = default) => throw new NotSupportedException();
        public Task Reopen(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
