using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubTwinEvents
{
    internal const int MaxSeenEventIds = 256;

    public static string IssueOpened(int number) => $"issue:{number}:opened";
    public static string IssueReopened(int number) => $"issue:{number}:reopened";
    public static string IssueClosed(int number) => $"issue:{number}:closed";
    public static string IssueEdited(int number, string title, string body) => $"issue:{number}:edited:{HashPair(title, body)}";
    public static string IssueCommented(long commentId) => $"issue-comment:{commentId}";
    public static string IssueLabeled(int number, string label) => $"issue:{number}:labeled:{label.Trim().ToLowerInvariant()}";

    public static string PrOpened(int number) => $"pr:{number}:opened";
    public static string PrReopened(int number) => $"pr:{number}:reopened";
    public static string PrSynchronized(int number, string headSha) => $"pr:{number}:sync:{headSha}";
    public static string PrCommented(long commentId) => $"pr-comment:{commentId}";
    public static string PrReviewed(long reviewId) => $"pr-review:{reviewId}";
    public static string PrChecksChanged(int number, string ciRevision) => $"pr:{number}:checks:{ciRevision}";
    public static string PrMerged(int number) => $"pr:{number}:merged";
    public static string PrClosed(int number) => $"pr:{number}:closed";
    public static string PrReady(int number, string headSha) => $"pr:{number}:ready:{headSha}";

    public static bool HasSeen(string[] seen, string eventId)
        => seen.Contains(eventId, StringComparer.Ordinal);

    public static string[] RecordSeen(string[] seen, string eventId, params string[] clearIds)
    {
        var filtered = clearIds.Length == 0
            ? seen
            : seen.Where(id => !clearIds.Contains(id, StringComparer.Ordinal)).ToArray();

        if (filtered.Contains(eventId, StringComparer.Ordinal))
        {
            return filtered;
        }

        return [.. filtered.Append(eventId).TakeLast(MaxSeenEventIds)];
    }

    public static string[] RecordSeenMany(string[] seen, IEnumerable<string> eventIds, params string[] clearIds)
    {
        var current = clearIds.Length == 0
            ? seen
            : seen.Where(id => !clearIds.Contains(id, StringComparer.Ordinal)).ToArray();

        var set = new HashSet<string>(current, StringComparer.Ordinal);
        var list = current.ToList();
        foreach (var id in eventIds)
        {
            if (set.Add(id))
            {
                list.Add(id);
            }
        }

        return list.Count > MaxSeenEventIds ? [.. list.Skip(list.Count - MaxSeenEventIds)] : [.. list];
    }

    public static string[] ClearSeen(string[] seen, params string[] clearIds)
        => seen.Where(id => !clearIds.Contains(id, StringComparer.Ordinal)).ToArray();

    public static GitHubComment[] MergeComment(GitHubComment[] existing, GitHubComment comment)
    {
        if (existing.Any(c => c.Id == comment.Id))
        {
            return existing.Select(c => c.Id == comment.Id ? comment : c).ToArray();
        }

        return [.. existing, comment];
    }

    public static GitHubReview[] MergeReview(GitHubReview[] existing, GitHubReview review)
    {
        if (existing.Any(r => r.Id == review.Id))
        {
            return existing.Select(r => r.Id == review.Id ? review : r).ToArray();
        }

        return [.. existing, review];
    }

    private static string HashPair(string title, string body)
    {
        var raw = $"{title ?? string.Empty}\n---\n{body ?? string.Empty}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }
}
