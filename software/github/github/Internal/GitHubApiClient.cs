using GitHub.Software.GitHub.Contracts;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GitHub.Software.GitHub.Internal;

internal sealed class GitHubApiClient(HttpClient http)
{
    public async Task<GitHubPrSummary[]> ListOpenPullRequestsAsync(string repoKey, CancellationToken ct)
    {
        using var response = await http.GetAsync($"repos/{repoKey}/pulls?state=open", ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var list = new List<GitHubPrSummary>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var number = item.GetProperty("number").GetInt32();
            var title = item.GetProperty("title").GetString() ?? string.Empty;
            var author = item.TryGetProperty("user", out var u) && u.TryGetProperty("login", out var l) ? l.GetString() ?? string.Empty : string.Empty;
            var sha = item.TryGetProperty("head", out var h) && h.TryGetProperty("sha", out var s) ? s.GetString() ?? string.Empty : string.Empty;
            list.Add(new GitHubPrSummary(number, title, author, sha));
        }

        return [.. list];
    }

    public async Task SubmitPullRequestReviewAsync(string prKey, string verdict, string body, CancellationToken ct)
    {
        var payload = new JsonObject { ["event"] = verdict, ["body"] = body }.ToJsonString();
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync($"repos/{prKey}/reviews", content, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task<GitHubIssueSummary> PostIssueCommentAsync(string issueKey, string body, CancellationToken ct)
    {
        var payload = new JsonObject { ["body"] = body }.ToJsonString();
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync($"repos/{issueKey}/comments", content, ct);
        response.EnsureSuccessStatusCode();
        return new GitHubIssueSummary(0, issueKey, "commented");
    }
}
