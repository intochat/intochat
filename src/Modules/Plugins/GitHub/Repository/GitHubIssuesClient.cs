using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Infrastructure.Contracts.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed class GitHubIssuesClient(GitHubHttpClient http)
{
    private const int MaxIssueBodyLength = 65536;
    private const int MaximumListPages = 1000;

    public async Task<GitHubIssueState> GetIssueAsync(GitHubRepository repository, int number, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.issue.snapshot");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.issue.number", number);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));

        var wire = (await http.GetAsync<GitHubIssueWire>(repository, $"{repository.RepositoryPath}/issues/{number}", deadline.Token).ConfigureAwait(false)).Body;
        if (wire.PullRequest is not null) { throw new GitHubUnavailableException($"GitHub item #{number} is a pull request, not an issue."); }
        if (wire.Number != number) { throw GitHubHttpClient.InvalidEvidence(); }
        return MapIssueState(repository, wire, number);
    }

    public async Task<GitHubIssueSummary[]> ListOpenIssuesAsync(
        GitHubRepository repository, string? label, string? assignee, CancellationToken cancellationToken)
    {
        var result = new List<GitHubIssueSummary>();
        var query = new StringBuilder($"{repository.RepositoryPath}/issues?state=open&sort=updated&direction=desc&per_page=100");
        if (!string.IsNullOrWhiteSpace(label)) { query.Append("&labels=").Append(Uri.EscapeDataString(label.Trim())); }
        if (!string.IsNullOrWhiteSpace(assignee)) { query.Append("&assignee=").Append(Uri.EscapeDataString(assignee.Trim())); }

        for (var pageNumber = 1; pageNumber <= MaximumListPages; pageNumber++)
        {
            var page = await http.GetAsync<GitHubIssueWire[]>(repository, $"{query}&page={pageNumber}", cancellationToken).ConfigureAwait(false);
            AddFilteredIssues(repository, page.Body, label, assignee, result);
            if (!page.HasNext) { break; }
        }

        return [.. result];
    }

    private void AddFilteredIssues(
        GitHubRepository repository, GitHubIssueWire[] items, string? label, string? assignee, List<GitHubIssueSummary> result)
    {
        foreach (var item in items)
        {
            if (item is null || item.PullRequest is not null) { continue; }
            var parsed = MapIssueState(repository, item, item.Number);
            if (!string.IsNullOrWhiteSpace(label) && !parsed.Labels.Contains(label.Trim(), StringComparer.OrdinalIgnoreCase)) { continue; }
            if (!string.IsNullOrWhiteSpace(assignee) && !parsed.Assignees.Contains(assignee.Trim(), StringComparer.OrdinalIgnoreCase)) { continue; }
            result.Add(parsed.ToSummary());
        }
    }

    public async Task<GitHubIssueState> CreateIssueAsync(
        GitHubRepository repository, string title, string body, string[]? labels, string[]? assignees, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.create_issue");
        activity?.SetTag("github.repository.id", repository.RepositoryId);

        var normalizedLabels = GitHubHttpClient.NormalizeUnique(labels);
        var normalizedAssignees = GitHubHttpClient.NormalizeUnique(assignees);
        var payloadJson = JsonSerializer.Serialize(
            new CreateIssuePayload(title.Trim(), string.IsNullOrWhiteSpace(body) ? null : body,
                normalizedLabels.Length > 0 ? normalizedLabels : null, normalizedAssignees.Length > 0 ? normalizedAssignees : null),
            PluginsPascalJsonContext.Default.CreateIssuePayload);
        var responseBody = await http.SendWriteJsonAsync(
            repository, GitHubWriteScope.IssuesWrite, HttpMethod.Post, $"{repository.RepositoryPath}/issues", payloadJson,
            "GitHub refused issue creation. Verify repository write access.", "GitHub issue could not be created.", cancellationToken).ConfigureAwait(false);
        var wire = JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.GitHubIssueWire) ?? throw GitHubHttpClient.InvalidEvidence();
        if (wire.Number <= 0) { throw GitHubHttpClient.InvalidEvidence(); }
        return MapIssueState(repository, wire, wire.Number);
    }

    public async Task<GitHubComment> CommentOnIssueAsync(
        GitHubRepository repository, int issueNumber, string body, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        using var activity = GitHubHttpClient.Activities.StartActivity("github.comment_on_issue");
        activity?.SetTag("github.repository.id", repository.RepositoryId).SetTag("github.issue.number", issueNumber);

        var payloadJson = JsonSerializer.Serialize(new CreateCommentPayload(body), PluginsPascalJsonContext.Default.CreateCommentPayload);
        var responseBody = await http.SendWriteJsonAsync(
            repository, GitHubWriteScope.IssuesWrite, HttpMethod.Post, $"{repository.RepositoryPath}/issues/{issueNumber}/comments",
            payloadJson, "GitHub refused commenting on the issue.", "GitHub comment could not be posted.", cancellationToken).ConfigureAwait(false);

        var comment = JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.GitHubCommentWire) ?? throw GitHubHttpClient.InvalidEvidence();
        var slug = $"{repository.Owner}/{repository.Name}";
        var author = comment.User?.Login ?? "bot";
        var url = !string.IsNullOrWhiteSpace(comment.HtmlUrl) ? comment.HtmlUrl : $"https://github.com/{slug}/issues/{issueNumber}#issuecomment-{comment.Id}";
        var commentBody = comment.Body ?? body;
        return new GitHubComment(comment.Id, author, commentBody, GitHubIssueState.FenceUntrustedComment(slug, repository.RepositoryId, issueNumber, comment.Id, author, commentBody), url, comment.CreatedAt ?? http.Time.GetUtcNow());
    }

    public Task<GitHubIssueState> EditIssueAsync(GitHubRepository repository, int issueNumber, string? title, string? body, CancellationToken cancellationToken) =>
        SendIssueWriteAsync(repository, issueNumber, HttpMethod.Patch, $"{repository.RepositoryPath}/issues/{issueNumber}",
            JsonSerializer.Serialize(new EditIssuePayload(title?.Trim(), body, null), PluginsPascalJsonContext.Default.EditIssuePayload),
            "GitHub refused editing the issue.", "GitHub issue could not be updated.",
            raw => MapIssueState(repository, JsonSerializer.Deserialize(raw, PluginsPascalJsonContext.Default.GitHubIssueWire) ?? throw GitHubHttpClient.InvalidEvidence(), issueNumber), cancellationToken);

    public Task<string[]> AddIssueLabelsAsync(GitHubRepository repository, int issueNumber, string[] labels, CancellationToken cancellationToken) =>
        SendIssueWriteAsync(repository, issueNumber, HttpMethod.Post, $"{repository.RepositoryPath}/issues/{issueNumber}/labels",
            JsonSerializer.Serialize(new IssueLabelsPayload(GitHubHttpClient.NormalizeUnique(labels)), PluginsPascalJsonContext.Default.IssueLabelsPayload),
            "GitHub refused labeling the issue.", "GitHub issue labels could not be added.",
            static raw => ConnectorJson.ExtractDistinctStrings(JsonSerializer.Deserialize(raw, PluginsPascalJsonContext.Default.JsonElement), "name"), cancellationToken);

    public async Task<string[]> RemoveIssueLabelAsync(GitHubRepository repository, int issueNumber, string label, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var responseBody = await http.SendWriteJsonAsync(repository, GitHubWriteScope.IssuesWrite, HttpMethod.Delete,
            $"{repository.RepositoryPath}/issues/{issueNumber}/labels/{Uri.EscapeDataString(label.Trim())}",
            null, "GitHub refused removing the issue label.", "GitHub issue label could not be removed.", cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(responseBody)
            ? []
            : ConnectorJson.ExtractDistinctStrings(JsonSerializer.Deserialize(responseBody, PluginsPascalJsonContext.Default.JsonElement), "name");
    }

    public Task<string[]> AssignIssueAsync(GitHubRepository repository, int issueNumber, string[] logins, CancellationToken cancellationToken) =>
        SendIssueWriteAsync(repository, issueNumber, HttpMethod.Post, $"{repository.RepositoryPath}/issues/{issueNumber}/assignees",
            JsonSerializer.Serialize(new IssueAssigneesPayload(GitHubHttpClient.NormalizeUnique(logins)), PluginsPascalJsonContext.Default.IssueAssigneesPayload),
            "GitHub refused assigning the issue.", "GitHub issue assignees could not be updated.",
            raw => ExtractAssignees(JsonSerializer.Deserialize(raw, PluginsPascalJsonContext.Default.GitHubIssueWire)), cancellationToken);

    public Task<GitHubIssueState> SetIssueOpenStateAsync(GitHubRepository repository, int issueNumber, bool open, CancellationToken cancellationToken) =>
        SendIssueWriteAsync(repository, issueNumber, HttpMethod.Patch, $"{repository.RepositoryPath}/issues/{issueNumber}",
            JsonSerializer.Serialize(new EditIssuePayload(null, null, open ? "open" : "closed"), PluginsPascalJsonContext.Default.EditIssuePayload),
            "GitHub refused updating the issue state.", "GitHub issue state could not be updated.",
            raw => MapIssueState(repository, JsonSerializer.Deserialize(raw, PluginsPascalJsonContext.Default.GitHubIssueWire) ?? throw GitHubHttpClient.InvalidEvidence(), issueNumber), cancellationToken);

    private async Task<T> SendIssueWriteAsync<T>(
        GitHubRepository repository, int issueNumber, HttpMethod method, string path, string? payloadJson,
        string deniedMessage, string failedMessage, Func<string, T> parse, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        var responseBody = await http.SendWriteJsonAsync(repository, GitHubWriteScope.IssuesWrite, method, path, payloadJson, deniedMessage, failedMessage, cancellationToken).ConfigureAwait(false);
        return parse(responseBody);
    }

    private GitHubIssueState MapIssueState(GitHubRepository repository, GitHubIssueWire wire, int number)
    {
        if (wire.RepositoryUrl is { Length: > 0 } repositoryUrl
            && !repositoryUrl.EndsWith($"/{repository.Owner}/{repository.Name}", StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubAccessDeniedException("The repository was renamed, transferred or no longer matches this connection. Reconnect GitHub.");
        }

        var slug = $"{repository.Owner}/{repository.Name}";
        var title = GitHubHttpClient.Bounded(wire.Title, 1024);
        var rawBody = wire.Body ?? string.Empty;
        var body = rawBody.Length <= MaxIssueBodyLength ? rawBody : rawBody[..MaxIssueBodyLength];
        var isOpen = string.Equals(wire.State ?? "open", "open", StringComparison.OrdinalIgnoreCase);
        var author = wire.User?.Login ?? "unknown";
        var labels = wire.Labels is { } labelEl ? ConnectorJson.ExtractDistinctStrings(labelEl, "name") : [];
        var assignees = ExtractAssignees(wire);
        var revision = GitHubHttpClient.Hash(JsonSerializer.Serialize(
            new IssueRevisionPayload(repository.RepositoryId, number, title, body, isOpen, labels, assignees, wire.Comments, wire.UpdatedAt),
            PluginsPascalJsonContext.Default.IssueRevisionPayload));

        return BuildIssueState(repository, wire, number, slug, title, body, isOpen, author, labels, assignees, revision);
    }

    private GitHubIssueState BuildIssueState(
        GitHubRepository repository, GitHubIssueWire wire, int number, string slug, string title, string body,
        bool isOpen, string author, string[] labels, string[] assignees, string revision) => new()
        {
            RepositoryId = repository.RepositoryId,
            Repository = slug,
            Number = number,
            Title = title,
            Body = body,
            FencedBody = GitHubIssueState.FenceUntrustedBody(slug, repository.RepositoryId, number, author, title, body),
            Url = wire.HtmlUrl ?? $"https://github.com/{slug}/issues/{number}",
            IsOpen = isOpen,
            Author = author,
            Labels = labels,
            Assignees = assignees,
            CommentCount = wire.Comments,
            CreatedAt = wire.CreatedAt ?? http.Time.GetUtcNow(),
            UpdatedAt = wire.UpdatedAt,
            ObservedAt = http.Time.GetUtcNow(),
            Revision = revision,
        };

    private static string[] ExtractAssignees(GitHubIssueWire? wire)
    {
        if (wire is null) { return []; }
        if (wire.Assignees is { Length: > 0 })
        {
            return GitHubHttpClient.NormalizeUnique(wire.Assignees.Select(static a => a.Login ?? "").ToArray());
        }
        return wire.Assignee?.Login is { Length: > 0 } single ? [single] : [];
    }
}
