using System.Text.Json;
using IntoChat.OS.Host.Webhooks;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

internal sealed record GitHubWebhookClassification(int? Number, bool Revoke, WebhookOutcome? Failure, string Event)
{
    public static GitHubWebhookClassification Fail(WebhookOutcome failure, string eventName) => new(null, false, failure, eventName);
}

internal static class GitHubWebhookHandler
{
    // A conversation comment on a PR arrives as issue_comment; the connection reconciles it as a PR comment under this name.
    internal const string PullRequestCommentEvent = "pull_request_comment";

    internal static GitHubWebhookClassification Classify(GitHubRepository repository, JsonElement payload, string eventName)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return GitHubWebhookClassification.Fail(WebhookOutcome.BadRequest, eventName);
        }

        if (eventName == "ping")
        {
            if (repository.IsDirectToken)
            {
                var pingRepoId = Number(payload, "repository", "id");
                return pingRepoId is null || pingRepoId == repository.RepositoryId
                    ? new(null, false, null, eventName)
                    : GitHubWebhookClassification.Fail(WebhookOutcome.Refused, eventName);
            }

            var appId = Number(payload, "hook", "app_id");
            return appId is null || appId == repository.AppId
                ? new(null, false, null, eventName)
                : GitHubWebhookClassification.Fail(WebhookOutcome.Refused, eventName);
        }

        if (!repository.IsDirectToken && Number(payload, "installation", "id") != repository.InstallationId)
        {
            return GitHubWebhookClassification.Fail(WebhookOutcome.Refused, eventName);
        }

        var action = String(payload, "action");
        if (!repository.IsDirectToken && eventName == "installation" && action is "deleted" or "suspend")
        {
            return new(null, true, null, eventName);
        }

        if (!repository.IsDirectToken && eventName == "installation_repositories")
        {
            var removed = payload.TryGetProperty("repositories_removed", out var repositories)
                && repositories.ValueKind == JsonValueKind.Array
                && repositories.EnumerateArray().Any(removed => Number(removed, "id") == repository.RepositoryId);
            return removed ? new(null, true, null, eventName) : GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);
        }

        if (Number(payload, "repository", "id") != repository.RepositoryId)
        {
            return GitHubWebhookClassification.Fail(WebhookOutcome.Refused, eventName);
        }

        if (eventName == "repository" && action is "deleted" or "transferred" or "renamed" or "archived")
        {
            return new(null, true, null, eventName);
        }

        if (!string.Equals(String(payload, "repository", "name"), repository.Name, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(String(payload, "repository", "owner", "login"), repository.Owner, StringComparison.OrdinalIgnoreCase))
        {
            return new(null, true, null, eventName);
        }

        switch (eventName)
        {
            case "pull_request":
                return action is "opened" or "reopened" or "synchronize" or "ready_for_review" or "converted_to_draft" or "closed" or "edited" or "review_requested"
                    ? NumberAt(payload, eventName, "number")
                    : GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);

            case "pull_request_review":
                return action is "submitted" or "dismissed"
                    ? NumberAt(payload, eventName, "pull_request", "number")
                    : GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);

            case "pull_request_review_comment":
                return action == "created"
                    ? NumberAt(payload, eventName, "pull_request", "number")
                    : GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);

            case "issues":
                return action is "opened" or "reopened" or "edited" or "labeled" or "unlabeled" or "closed" or "assigned" or "unassigned"
                    ? NumberAt(payload, eventName, "issue", "number")
                    : GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);

            case "issue_comment":
                if (action != "created")
                {
                    return GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);
                }

                if (!TryProperty(payload, ["issue"], out var issue) || issue.ValueKind != JsonValueKind.Object)
                {
                    return GitHubWebhookClassification.Fail(WebhookOutcome.BadRequest, eventName);
                }

                return NumberAt(issue, issue.TryGetProperty("pull_request", out _) ? PullRequestCommentEvent : eventName, "number");

            case "workflow_run":
                if (action != "completed")
                {
                    return GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);
                }

                var numbers = payload.TryGetProperty("workflow_run", out var run) && run.TryGetProperty("pull_requests", out var prs) && prs.ValueKind == JsonValueKind.Array
                    ? prs.EnumerateArray().Select(pr => Number(pr, "number")).OfType<long>().Where(static n => n is > 0 and <= int.MaxValue).Distinct().ToArray()
                    : [];
                return new(numbers.Length == 1 ? (int)numbers[0] : null, false, null, eventName);

            case "check_run" or "check_suite" or "status":
                return new(null, false, null, eventName);

            default:
                return GitHubWebhookClassification.Fail(WebhookOutcome.Ignored, eventName);
        }
    }

    internal static RepositoryEvent ToEvent(
        string delivery,
        GitHubWebhookClassification classification,
        JsonElement payload,
        string hash,
        long? installation,
        long? repository,
        long? app)
    {
        var merged = TryProperty(payload, ["pull_request", "merged"], out var mergedProp) && mergedProp.ValueKind == JsonValueKind.True;
        var commentLine = Number(payload, "comment", "line") ?? Number(payload, "comment", "original_line");
        return new(
            delivery,
            classification.Event,
            classification.Revoke ? "revoked" : String(payload, "action"),
            classification.Number,
            hash,
            installation,
            repository,
            app,
            Author: String(payload, "pull_request", "user", "login") ?? String(payload, "issue", "user", "login") ?? String(payload, "sender", "login"),
            ReviewState: classification.Event == "pull_request_review"
                ? String(payload, "action") == "dismissed" ? "dismissed" : String(payload, "review", "state")?.ToLowerInvariant()
                : null,
            RequestedReviewer: String(payload, "requested_reviewer", "login") ?? String(payload, "requested_team", "slug"),
            CommentAuthor: classification.Event is "issue_comment" or PullRequestCommentEvent or "pull_request_review_comment"
                ? String(payload, "comment", "user", "login")
                : classification.Event == "pull_request_review" ? String(payload, "review", "user", "login") : null,
            Conclusion: String(payload, "workflow_run", "conclusion"),
            Assignee: String(payload, "assignee", "login"),
            CommentId: Number(payload, "comment", "id"),
            CommentUrl: String(payload, "comment", "html_url"),
            CommentBody: String(payload, "comment", "body"),
            CommentPath: String(payload, "comment", "path"),
            CommentLine: commentLine is > 0 and <= int.MaxValue ? (int)commentLine.Value : null,
            CommentCreatedAt: Timestamp(payload, "comment", "created_at"),
            ReviewId: Number(payload, "review", "id"),
            ReviewUrl: String(payload, "review", "html_url"),
            ReviewBody: String(payload, "review", "body"),
            ReviewCommitSha: String(payload, "review", "commit_id"),
            ReviewSubmittedAt: Timestamp(payload, "review", "submitted_at"),
            Label: String(payload, "label", "name"),
            Merged: merged,
            MergeSha: String(payload, "pull_request", "merge_commit_sha"),
            MergedBy: String(payload, "pull_request", "merged_by", "login"),
            Actor: String(payload, "sender", "login"));
    }

    private static GitHubWebhookClassification NumberAt(JsonElement payload, string eventName, params string[] path)
    {
        var number = Number(payload, path);
        return number is > 0 and <= int.MaxValue
            ? new((int)number.Value, false, null, eventName)
            : GitHubWebhookClassification.Fail(WebhookOutcome.BadRequest, eventName);
    }

    internal static string? String(JsonElement value, params string[] path) => TryProperty(value, path, out var found) && found.ValueKind == JsonValueKind.String ? found.GetString() : null;
    internal static long? Number(JsonElement value, params string[] path) => TryProperty(value, path, out var found) && found.ValueKind == JsonValueKind.Number && found.TryGetInt64(out var number) ? number : null;
    internal static DateTimeOffset? Timestamp(JsonElement value, params string[] path) => TryProperty(value, path, out var found) && found.ValueKind == JsonValueKind.String && found.TryGetDateTimeOffset(out var dt) ? dt : null;
    internal static bool TryProperty(JsonElement value, string[] path, out JsonElement found)
    {
        foreach (var part in path)
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out value))
            {
                found = default;
                return false;
            }
        }

        found = value;
        return true;
    }
}
