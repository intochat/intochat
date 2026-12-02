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

// Ino following the brain's GitHub and Linear twins. Declared [Reacts]: the kernel wakes this brain's one follower on
// GitHub issue/PR signals and Linear issue/comment signals, with no activation step; the notices the person's policy keeps go to the inbox.
[Neuron(TypeName)]
[Reacts(typeof(IGitHubIssue), typeof(GitHubIssueOpened))]
[Reacts(typeof(IGitHubIssue), typeof(GitHubIssueCommented))]
[Reacts(typeof(IGitHubIssue), typeof(GitHubIssueClosed))]
[Reacts(typeof(IGitHubPullRequest), typeof(GitHubPrOpened))]
[Reacts(typeof(IGitHubPullRequest), typeof(GitHubPrReviewed))]
[Reacts(typeof(IGitHubPullRequest), typeof(GitHubPrChecksChanged))]
[Reacts(typeof(IGitHubPullRequest), typeof(GitHubPrMerged))]
[Reacts(typeof(ILinearIssue), typeof(LinearIssueCreated))]
[Reacts(typeof(ILinearIssue), typeof(LinearIssueTransitioned))]
[Reacts(typeof(ILinearIssue), typeof(LinearIssueUpdated))]
[Reacts(typeof(ILinearIssue), typeof(LinearCommentAdded))]
internal sealed class InoNotices : Neuron<InoNoticesState>
{
    private IUserSettings Settings => Brain.Get<IUserSettings>(IUserSettings.DefaultKey);
    private INotificationsInbox Inbox => Brain.Get<INotificationsInbox>(INotificationsInbox.DefaultKey);

    public const string TypeName = "ino.notices";
    // A declarative follower is the brain's singleton at the "default" key.
    public const string DefaultKey = "default";
    // Per source: "important" (the default), "all", or "off". Settings > Variables or Ino's os_settings_set_variable sets them.
    public const string GitHubPolicyVariable = "ino.notices.github";
    public const string LinearPolicyVariable = "ino.notices.linear";
    internal const int MaxSeen = 256;

    [On]
    public Task On(GitHubIssueOpened opened)
    {
        var notice = ForGitHubIssueOpened(opened);
        return NotifyAsync(GitHubPolicyVariable, notice, notice);
    }

    [On]
    public Task On(GitHubIssueCommented commented)
        => NotifyAsync(GitHubPolicyVariable, ForGitHubIssueCommented(commented), important: null);

    [On]
    public Task On(GitHubIssueClosed closed)
        => NotifyAsync(GitHubPolicyVariable, ForGitHubIssueClosed(closed), important: null);

    [On]
    public Task On(GitHubPrOpened opened)
        => NotifyAsync(GitHubPolicyVariable, ForGitHubPrOpened(opened), important: null);

    [On]
    public Task On(GitHubPrReviewed reviewed)
    {
        var notice = ForGitHubPrReviewed(reviewed);
        return NotifyAsync(GitHubPolicyVariable, notice, notice);
    }

    [On]
    public Task On(GitHubPrChecksChanged checks)
        => NotifyAsync(GitHubPolicyVariable, ForGitHubPrChecks(checks, important: false), ForGitHubPrChecks(checks, important: true));

    [On]
    public Task On(GitHubPrMerged merged)
        => NotifyAsync(GitHubPolicyVariable, ForGitHubPrMerged(merged), important: null);

    [On]
    public Task On(LinearIssueCreated created)
    {
        var notice = ForLinearIssueCreated(created);
        return NotifyAsync(LinearPolicyVariable, notice, notice);
    }

    [On]
    public Task On(LinearIssueTransitioned transitioned)
        => NotifyAsync(LinearPolicyVariable, ForLinearIssueTransitioned(transitioned), important: null);

    [On]
    public Task On(LinearIssueUpdated updated)
        => NotifyAsync(LinearPolicyVariable, ForLinearIssueUpdated(updated), important: null);

    [On]
    public Task On(LinearCommentAdded added)
    {
        var notice = ForLinearComment(added);
        return NotifyAsync(LinearPolicyVariable, notice, notice);
    }

    internal static InoNotice ForGitHubIssueOpened(GitHubIssueOpened opened)
    {
        var where = Where(opened.Repository, $"#{opened.Number}");
        var body = string.IsNullOrWhiteSpace(opened.Title) ? where : $"{where} {opened.Title}";
        var key = $"{opened.Repository}#{opened.Number}|opened|{opened.EventId ?? opened.Title}";
        return new($"New issue: {where}", body, NotificationPriority.Normal, "github", Blank(opened.Url), key);
    }

    internal static InoNotice ForGitHubIssueCommented(GitHubIssueCommented commented)
    {
        var where = Where(commented.Repository, $"#{commented.Number}");
        var body = string.IsNullOrWhiteSpace(commented.Title) ? where : $"{where} {commented.Title}";
        var key = $"{commented.Repository}#{commented.Number}|comment|{commented.CommentId}";
        return new($"{Who(commented.Author)} commented on {where}", body, NotificationPriority.Low, "github", Blank(commented.CommentUrl) ?? Blank(commented.Url), key);
    }

    internal static InoNotice ForGitHubIssueClosed(GitHubIssueClosed closed)
    {
        var where = Where(closed.Repository, $"#{closed.Number}");
        var body = string.IsNullOrWhiteSpace(closed.Title) ? where : $"{where} {closed.Title}";
        var key = $"{closed.Repository}#{closed.Number}|closed|{closed.EventId ?? closed.Title}";
        return new($"Issue closed: {where}", body, NotificationPriority.Low, "github", Blank(closed.Url), key);
    }

    internal static InoNotice ForGitHubPrOpened(GitHubPrOpened opened)
    {
        var where = Where(opened.Repository, $"#{opened.Number}");
        var body = string.IsNullOrWhiteSpace(opened.Title) ? where : $"{where} {opened.Title}";
        var key = $"{opened.Repository}#{opened.Number}|opened|{opened.EventId ?? opened.HeadSha}";
        return new($"PR opened: {where}", body, NotificationPriority.Low, "github", Blank(opened.Url), key);
    }

    internal static InoNotice ForGitHubPrReviewed(GitHubPrReviewed reviewed)
    {
        var where = Where(reviewed.Repository, $"#{reviewed.Number}");
        var body = string.IsNullOrWhiteSpace(reviewed.Title) ? where : $"{where} {reviewed.Title}";
        var headline = reviewed.Verdict switch
        {
            GitHubReviewVerdict.Approve => $"{Who(reviewed.Reviewer)} approved {where}",
            GitHubReviewVerdict.RequestChanges => $"{Who(reviewed.Reviewer)} requested changes on {where}",
            _ => $"{Who(reviewed.Reviewer)} reviewed {where}",
        };
        var priority = reviewed.Verdict == GitHubReviewVerdict.RequestChanges ? NotificationPriority.High : NotificationPriority.Normal;
        var key = $"{reviewed.Repository}#{reviewed.Number}|reviewed|{reviewed.ReviewId}";
        return new(headline, body, priority, "github", Blank(reviewed.Url), key);
    }

    internal static InoNotice? ForGitHubPrChecks(GitHubPrChecksChanged checks, bool important)
    {
        var where = Where(checks.Repository, $"#{checks.Number}");
        var body = string.IsNullOrWhiteSpace(checks.Title) ? where : $"{where} {checks.Title}";
        var key = $"{checks.Repository}#{checks.Number}|checks|{checks.HeadSha}|{checks.CiStatus}";
        return checks.CiStatus switch
        {
            "failure" => new($"CI failed on {where}", body, NotificationPriority.High, "github", Blank(checks.Url), key),
            "success" when !important => new($"CI passed on {where}", body, NotificationPriority.Low, "github", Blank(checks.Url), key),
            _ => null,
        };
    }

    internal static InoNotice ForGitHubPrMerged(GitHubPrMerged merged)
    {
        var where = Where(merged.Repository, $"#{merged.Number}");
        var body = string.IsNullOrWhiteSpace(merged.Title) ? where : $"{where} {merged.Title}";
        var key = $"{merged.Repository}#{merged.Number}|merged|{merged.MergeSha}";
        return new($"PR merged: {where}", body, NotificationPriority.Low, "github", Blank(merged.Url), key);
    }

    internal static InoNotice ForLinearIssueCreated(LinearIssueCreated created)
    {
        var where = string.IsNullOrWhiteSpace(created.Identifier) ? "a Linear issue" : created.Identifier;
        var body = string.IsNullOrWhiteSpace(created.Title) ? where : $"{where} {created.Title}";
        var key = $"{created.SubjectKey}|created|{created.Version}";
        return new($"New Linear issue {where}", body, NotificationPriority.Normal, "linear", Blank(created.Url), key);
    }

    internal static InoNotice ForLinearIssueTransitioned(LinearIssueTransitioned transitioned)
    {
        var where = string.IsNullOrWhiteSpace(transitioned.Identifier) ? "a Linear issue" : transitioned.Identifier;
        var body = string.IsNullOrWhiteSpace(transitioned.Title) ? where : $"{where} {transitioned.Title}";
        var key = $"{transitioned.SubjectKey}|transition|{transitioned.ToStatus}|{transitioned.Version}";
        return new($"{where} moved to {transitioned.ToStatus}", body, NotificationPriority.Low, "linear", Blank(transitioned.Url), key);
    }

    internal static InoNotice ForLinearIssueUpdated(LinearIssueUpdated updated)
    {
        var where = string.IsNullOrWhiteSpace(updated.Identifier) ? "a Linear issue" : updated.Identifier;
        var body = string.IsNullOrWhiteSpace(updated.Title) ? where : $"{where} {updated.Title}";
        var key = $"{updated.SubjectKey}|{(updated.Removed ? "remove" : "update")}|{updated.Version}";
        var headline = updated.Removed
            ? $"{where} removed"
            : $"{where} updated" + (updated.Status is { Length: > 0 } state ? $" · {state}" : "");
        return new(headline, body, NotificationPriority.Low, "linear", Blank(updated.Url), key);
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
            var settings = await Settings.Read().ConfigureAwait(true);
            var value = settings.Variables?.FirstOrDefault(v => string.Equals(v.Key, variable, StringComparison.Ordinal))?.Value?.Trim().ToLowerInvariant();
            return value is "all" or "off" ? value : "important";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogDebug(error, "Reading the notice policy failed; the default applies.");
            return "important";
        }
    }

    private static string Where(string repository, string item) => string.IsNullOrWhiteSpace(repository) ? item : $"{repository}{item}";

    private static string Who(string? login) => string.IsNullOrWhiteSpace(login) ? "Someone" : login;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
