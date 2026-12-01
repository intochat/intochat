using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Notifications;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

public sealed record InoNoticesState
{
    public string[] Seen { get; init; } = [];
    public int Sent { get; init; }
}

// A notice Ino put in the brain's inbox; the journal and tests read it.
[Signal("ino.notice-sent")]
public sealed record InoNoticeSent(string Category, string Title, string DedupeKey) : Signal;

// One notice the policy kept: what the inbox shows.
public sealed record InoNotice(string Title, string Body, NotificationPriority Priority, string Category, string? Url, string DedupeKey);

// Ino following the brain's GitHub and Linear connections. Declared [Reacts]: the kernel wakes this brain's one follower on the
// first PullRequestChanged, IssueChanged or IssueReplyDrafted a GitHub connection journals, or LinearIssueChanged or
// LinearCommentAdded a Linear workspace journals, with no activation step; the notices the person's policy keeps go to the inbox.
[Neuron(TypeName)]
[Reacts(typeof(IRepository), typeof(PullRequestChanged))]
[Reacts(typeof(IRepository), typeof(IssueChanged))]
[Reacts(typeof(IRepository), typeof(IssueReplyDrafted))]
[Reacts(typeof(ILinearWorkspace), typeof(LinearIssueChanged))]
[Reacts(typeof(ILinearWorkspace), typeof(LinearCommentAdded))]
internal sealed partial class InoNotices : Neuron<InoNoticesState>
{
    [Slot(Key = IUserSettings.DefaultKey, Required = false)] private partial IUserSettings? Settings { get; }
    [Slot(Key = INotificationsInbox.DefaultKey)] private partial INotificationsInbox Inbox { get; }

    public const string TypeName = "ino.notices";
    // A declarative follower is the brain's singleton at the "default" key.
    public const string DefaultKey = "default";
    // Per source: "important" (the default), "all", or "off". Settings > Variables or Ino's os_settings_set_variable sets them.
    public const string GitHubPolicyVariable = "ino.notices.github";
    public const string LinearPolicyVariable = "ino.notices.linear";
    internal const int MaxSeen = 256;

    [On] public Task On(PullRequestChanged changed) => NotifyAsync(GitHubPolicyVariable, ForPullRequest(changed, Important: false), ForPullRequest(changed, Important: true));

    [On] public Task On(IssueChanged changed) => NotifyAsync(GitHubPolicyVariable, ForIssue(changed, Important: false), ForIssue(changed, Important: true));

    [On] public Task On(IssueReplyDrafted drafted) => NotifyAsync(GitHubPolicyVariable, ForDraft(drafted), ForDraft(drafted));

    [On] public Task On(LinearIssueChanged changed) => NotifyAsync(LinearPolicyVariable, ForLinearIssue(changed, Important: false), ForLinearIssue(changed, Important: true));

    [On] public Task On(LinearCommentAdded added) => NotifyAsync(LinearPolicyVariable, ForLinearComment(added), ForLinearComment(added));

    // all: everything a connection reports; important: CI failures, review requests and submitted reviews, assignments, new
    // issues, reply drafts waiting for the person, and comments on Linear issues.
    internal static InoNotice? ForPullRequest(PullRequestChanged changed, bool Important)
    {
        var where = Where(changed.Repository, $"#{changed.Number}");
        var title = string.IsNullOrWhiteSpace(changed.Title) ? where : $"{where} {changed.Title}";
        var key = $"{changed.SubjectKey}|{changed.Kind}|{changed.Version}";
        InoNotice Notice(string headline, NotificationPriority priority) => new(headline, title, priority, "github", Blank(changed.Url), key);
        return changed.Kind switch
        {
            PullRequestKind.ChecksChanged when changed.CiStatus == "failure" => Notice($"CI failed on {where}", NotificationPriority.High),
            PullRequestKind.ChecksChanged when !Important && changed.CiStatus == "success" => Notice($"CI passed on {where}", NotificationPriority.Low),
            PullRequestKind.ReviewRequested => Notice($"Review requested on {where}" + (changed.RequestedReviewer is { Length: > 0 } who ? $" from {who}" : ""), NotificationPriority.High),
            PullRequestKind.Reviewed => Notice(ReviewHeadline(changed, where), changed.ReviewState == "changes_requested" ? NotificationPriority.High : NotificationPriority.Normal),
            PullRequestKind.Commented when !Important => Notice($"{Who(changed.CommentAuthor)} commented on {where}", NotificationPriority.Low),
            PullRequestKind.Opened when !Important => Notice($"PR opened: {where}", NotificationPriority.Low),
            PullRequestKind.ReadyForReview when !Important => Notice($"Ready for review: {where}", NotificationPriority.Normal),
            PullRequestKind.Closed when !Important => Notice($"PR closed: {where}", NotificationPriority.Low),
            _ => null,
        };
    }

    internal static InoNotice? ForIssue(IssueChanged changed, bool Important)
    {
        var where = Where(changed.Repository, $"#{changed.Number}");
        var title = string.IsNullOrWhiteSpace(changed.Title) ? where : $"{where} {changed.Title}";
        var key = $"{changed.SubjectKey}|{changed.Action}|{changed.Version}";
        InoNotice Notice(string headline, NotificationPriority priority) => new(headline, title, priority, "github", Blank(changed.Url), key);
        return changed.Action switch
        {
            "opened" => Notice($"New issue: {where}", NotificationPriority.Normal),
            "assigned" => Notice($"Issue {where} assigned to {Who(changed.Assignee)}", NotificationPriority.High),
            "created" when !Important => Notice($"{Who(changed.CommentAuthor)} commented on {where}", NotificationPriority.Low),
            "reopened" or "closed" when !Important => Notice($"Issue {changed.Action}: {where}", NotificationPriority.Low),
            _ => null,
        };
    }

    internal static InoNotice ForDraft(IssueReplyDrafted drafted)
    {
        var where = Where(drafted.Repository, $"#{drafted.Number}");
        return new($"Reply drafted for {where}: ask Ino to post or dismiss it",
            string.IsNullOrWhiteSpace(drafted.Title) ? where : $"{where} {drafted.Title}",
            NotificationPriority.High, "github", Blank(drafted.Url), $"{drafted.SubjectKey}|drafted|{drafted.PreviewId}");
    }

    internal static InoNotice? ForLinearIssue(LinearIssueChanged changed, bool Important)
    {
        var where = string.IsNullOrWhiteSpace(changed.Identifier) ? "a Linear issue" : changed.Identifier;
        var key = $"{changed.SubjectKey}|{changed.Action}|{changed.Version}";
        InoNotice Notice(string headline, NotificationPriority priority) => new(headline, string.IsNullOrWhiteSpace(changed.Title) ? where : $"{where} {changed.Title}",
            priority, "linear", Blank(changed.Url), key);
        return changed.Action switch
        {
            "create" => Notice($"New Linear issue {where}", NotificationPriority.Normal),
            "update" when !Important => Notice($"{where} updated" + (changed.State is { Length: > 0 } state ? $" · {state}" : ""), NotificationPriority.Low),
            "remove" when !Important => Notice($"{where} removed", NotificationPriority.Low),
            _ => null,
        };
    }

    internal static InoNotice ForLinearComment(LinearCommentAdded added)
        => new($"{Who(added.Author)} commented on {(string.IsNullOrWhiteSpace(added.Identifier) ? "a Linear issue" : added.Identifier)}",
            "Open the issue to read the comment.", NotificationPriority.Normal, "linear", Blank(added.Url), $"{added.SubjectKey}|comment|{added.CommentId}");

    private async Task NotifyAsync(string policyVariable, InoNotice? all, InoNotice? important)
    {
        var policy = await ReadPolicyAsync(policyVariable).ConfigureAwait(true);
        var notice = policy switch { "off" => null, "all" => all, _ => important };
        if (notice is null || State.Seen.Contains(notice.DedupeKey, StringComparer.Ordinal)) { return; }

        await Inbox.SendAsync(new NotificationRequest(notice.Title, notice.Body, notice.Priority, notice.Category, notice.Url, notice.DedupeKey)).ConfigureAwait(true);
        await Save(State with { Seen = [.. State.Seen.Append(notice.DedupeKey).TakeLast(MaxSeen)], Sent = State.Sent + 1 },
            new InoNoticeSent(notice.Category, notice.Title, notice.DedupeKey)).ConfigureAwait(true);
    }

    private async Task<string> ReadPolicyAsync(string variable)
    {
        try
        {
            if (Settings is not { } source) { return "important"; }
            var settings = await source.Read().ConfigureAwait(true);
            var value = settings.Variables?.FirstOrDefault(v => string.Equals(v.Key, variable, StringComparison.Ordinal))?.Value?.Trim().ToLowerInvariant();
            return value is "all" or "off" ? value : "important";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogDebug(error, "Reading the notice policy failed; the default applies.");
            return "important";
        }
    }

    private static string ReviewHeadline(PullRequestChanged changed, string where) => changed.ReviewState switch
    {
        "approved" => $"{Who(changed.CommentAuthor)} approved {where}",
        "changes_requested" => $"{Who(changed.CommentAuthor)} requested changes on {where}",
        "dismissed" => $"A review was dismissed on {where}",
        _ => $"{Who(changed.CommentAuthor)} reviewed {where}",
    };

    private static string Where(string repository, string item) => string.IsNullOrWhiteSpace(repository) ? item : $"{repository}{item}";

    private static string Who(string? login) => string.IsNullOrWhiteSpace(login) ? "Someone" : login;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
