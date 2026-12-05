using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Linear;

internal sealed record LinearIdentity(string OrganizationId, string OrganizationName, string UrlKey, string ViewerName);

internal sealed record LinearComment(string Id, string IssueId, string Identifier, string Author, string Url, DateTimeOffset CreatedAt, string Body = "");

internal sealed class LinearAccessDeniedException(string message) : Exception(message);

// Linear's GraphQL API. A personal API key (lin_api_) goes in the Authorization header as is; an OAuth access token as Bearer.
internal interface ILinearApi
{
    Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct);

    Task<LinearIssueState[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct);

    Task<LinearComment[]> ListCommentsCreatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct);

    // An organization webhook for Issue and Comment events, signed with the connection's own secret. Its id, or null when the
    // credential may not manage webhooks (that needs an admin of the workspace).
    Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct);

    // False when the webhook is gone; the caller creates a new one.
    Task<bool> UpdateWebhookAsync(string token, string webhookId, Uri url, string secret, CancellationToken ct);

    Task DeleteWebhookAsync(string token, string webhookId, CancellationToken ct);

    // Revokes an OAuth grant this kernel signed in (not one the cloud brokered) at Linear: its refresh token first, then its access
    // token, authenticated as the OAuth client. Revoked only when Linear revoked both or holds them invalid already; Failed
    // otherwise (the caller keeps the grant and retries). RefreshRevoked says the refresh token is gone even when the access
    // token was not, so a retry sends the access token only; refreshRevoked runs as soon as Linear confirms it, before the access
    // token is sent, so the caller can persist that first.
    Task<LinearRevokeResult> RevokeAsync(string clientId, string? clientSecret, string accessToken, string? refreshToken, Func<Task> refreshRevoked, CancellationToken ct);

    Task<LinearIssueState?> CreateIssueAsync(
        string token,
        string teamKey,
        string title,
        string description,
        string? project,
        string? milestone,
        string? parentId,
        int priority,
        string[]? labels,
        CancellationToken ct) => Task.FromResult<LinearIssueState?>(null);

    Task<LinearIssueState?> UpdateIssueStateAsync(string token, string issueIdOrIdentifier, string statusName, CancellationToken ct)
        => Task.FromResult<LinearIssueState?>(null);

    Task<LinearIssueState?> UpdateIssueSpecAsync(string token, string issueIdOrIdentifier, string? title, string? description, string[]? addBlockedBy, CancellationToken ct)
        => Task.FromResult<LinearIssueState?>(null);

    Task<LinearIssueState?> AssignIssueAsync(string token, string issueIdOrIdentifier, string? userOrAgent, CancellationToken ct)
        => Task.FromResult<LinearIssueState?>(null);

    Task<LinearCommentEntry?> CreateCommentAsync(string token, string issueIdOrIdentifier, string markdown, CancellationToken ct)
        => Task.FromResult<LinearCommentEntry?>(null);

    Task<LinearMilestoneSummary?> EnsureProjectMilestoneAsync(string token, string projectSlugOrId, string name, string description, CancellationToken ct)
        => Task.FromResult<LinearMilestoneSummary?>(null);

    Task<LinearIssueState?> ReadIssueAsync(string token, string issueIdOrIdentifier, CancellationToken ct)
        => Task.FromResult<LinearIssueState?>(null);

    Task<LinearProjectState?> ReadProjectAsync(string token, string projectSlugOrId, CancellationToken ct)
        => Task.FromResult<LinearProjectState?>(null);

    Task<LinearTeamState?> ReadTeamAsync(string token, string teamKey, CancellationToken ct)
        => Task.FromResult<LinearTeamState?>(null);
}

internal readonly record struct LinearRevokeResult(LinearRevocation Outcome, bool RefreshRevoked);

// NoClient: no client id is configured to revoke with. NotGrantOwner: the cloud will never revoke this brokered grant.
internal enum LinearRevocation { Revoked, Failed, NoClient, NotGrantOwner }

internal sealed class LinearApi(IEgress egress, IOptions<LinearOptions> options) : ILinearApi
{
    // The one host the Linear client may reach (EgressPolicy.FixedHosts).
    public const string Host = "api.linear.app";

    public const string HttpClientName = "IntoChat.OS.Linear";
    internal const int Page = 100;

    private const string IssueFields = """
        id identifier title description url priority createdAt updatedAt
        state { name }
        assignee { name displayName }
        team { key }
        project { id slugId name }
        projectMilestone { id name }
        parent { identifier }
        labels { nodes { name } }
        relations { nodes { type relatedIssue { identifier } } }
        inverseRelations { nodes { type issue { identifier } } }
        """;

    private const string IdentityQuery = "query { viewer { id name displayName } organization { id name urlKey } }";

    private const string IssuesQuery = """
        query($since: DateTimeOrDuration!, $after: String) {
          issues(first: 100, after: $after, orderBy: updatedAt, filter: { updatedAt: { gt: $since } }) {
            pageInfo { hasNextPage endCursor }
            nodes {
        """ + IssueFields + """
            }
          }
        }
        """;

    private const string CommentsQuery = """
        query($since: DateTimeOrDuration!) {
          comments(first: 100, orderBy: createdAt, filter: { createdAt: { gt: $since } }) {
            nodes { id body url createdAt user { name displayName } issue { id identifier } }
          }
        }
        """;

    private const string TeamsByKeyQuery = """
        query($key: String!) {
          teams(filter: { key: { eq: $key } }) {
            nodes {
              id key name
              states { nodes { id name } }
              projects(first: 50) { nodes { id slugId name } }
            }
          }
        }
        """;

    private const string TeamWithIssuesQuery = """
        query($key: String!) {
          teams(filter: { key: { eq: $key } }) {
            nodes {
              id key name
              organization { id name }
              projects(first: 50) { nodes { id slugId name } }
              issues(first: 100, orderBy: updatedAt) {
                nodes {
        """ + IssueFields + """
                }
              }
            }
          }
        }
        """;

    private const string IssueByIdQuery = """
        query($id: String!) {
          issue(id: $id) {
        """ + IssueFields + """
            team { id key states { nodes { id name } } }
            comments(first: 100) {
              nodes { id body url createdAt user { name displayName } }
            }
          }
        }
        """;

    private const string ProjectsListQuery = """
        query {
          projects(first: 100) {
            nodes {
              id slugId name description url updatedAt
              teams { nodes { key } }
              projectMilestones { nodes { id name description targetDate sortOrder } }
              issues(first: 100) {
                nodes {
        """ + IssueFields + """
                }
              }
            }
          }
        }
        """;

    private const string IssueLabelsQuery = "query { issueLabels(first: 200) { nodes { id name } } }";

    private const string UsersQuery = "query { users(first: 200) { nodes { id name displayName email } } }";

    private const string IssueCreateMutation = """
        mutation($input: IssueCreateInput!) {
          issueCreate(input: $input) {
            success
            issue {
        """ + IssueFields + """
            }
          }
        }
        """;

    private const string IssueUpdateMutation = """
        mutation($id: String!, $input: IssueUpdateInput!) {
          issueUpdate(id: $id, input: $input) {
            success
            issue {
        """ + IssueFields + """
            }
          }
        }
        """;

    private const string IssueRelationCreateMutation = """
        mutation($input: IssueRelationCreateInput!) {
          issueRelationCreate(input: $input) { success }
        }
        """;

    private const string CommentCreateMutation = """
        mutation($input: CommentCreateInput!) {
          commentCreate(input: $input) {
            success
            comment { id body url createdAt user { name displayName } }
          }
        }
        """;

    private const string ProjectMilestoneCreateMutation = """
        mutation($input: ProjectMilestoneCreateInput!) {
          projectMilestoneCreate(input: $input) {
            success
            projectMilestone { id name description targetDate sortOrder }
          }
        }
        """;

    private const string WebhookCreate = """
        mutation($input: WebhookCreateInput!) { webhookCreate(input: $input) { success webhook { id } } }
        """;

    private const string WebhookUpdate = """
        mutation($id: String!, $input: WebhookUpdateInput!) { webhookUpdate(id: $id, input: $input) { success } }
        """;

    private const string WebhookDelete = """
        mutation($id: String!) { webhookDelete(id: $id) { success } }
        """;

    public async Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct)
    {
        using var document = await QueryAsync(token, IdentityQuery, variables: null, ct).ConfigureAwait(false);
        var data = document.RootElement.GetProperty("data");
        var organization = data.GetProperty("organization");
        var viewer = data.GetProperty("viewer");
        return new LinearIdentity(
            organization.GetProperty("id").GetString()!,
            organization.GetProperty("name").GetString() ?? "",
            organization.TryGetProperty("urlKey", out var urlKey) ? urlKey.GetString() ?? "" : "",
            Text(viewer, "displayName") ?? Text(viewer, "name") ?? "");
    }

    public async Task<LinearIssueState[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        var collected = new List<LinearIssueState>();
        string? after = null;
        for (var page = 0; page < 20; page++)
        {
            using var document = await QueryAsync(token, IssuesQuery, Variables(writer =>
            {
                writer.WriteString("since", since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
                if (after is not null) { writer.WriteString("after", after); }
            }), ct).ConfigureAwait(false);

            var issues = document.RootElement.GetProperty("data").GetProperty("issues");
            foreach (var node in issues.GetProperty("nodes").EnumerateArray())
            {
                collected.Add(Issue(node));
            }

            if (!issues.TryGetProperty("pageInfo", out var pageInfo)
                || pageInfo.ValueKind != JsonValueKind.Object
                || !pageInfo.TryGetProperty("hasNextPage", out var hasNext)
                || hasNext.ValueKind != JsonValueKind.True
                || Text(pageInfo, "endCursor") is not { Length: > 0 } cursor)
            {
                break;
            }

            after = cursor;
        }

        return [.. collected];
    }

    public async Task<LinearComment[]> ListCommentsCreatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        using var document = await QueryAsync(token, CommentsQuery, Since(since), ct).ConfigureAwait(false);
        return [.. document.RootElement.GetProperty("data").GetProperty("comments").GetProperty("nodes").EnumerateArray()
            .Where(static node => node.TryGetProperty("issue", out var issue) && issue.ValueKind == JsonValueKind.Object)
            .Select(static node => new LinearComment(
                node.GetProperty("id").GetString()!,
                node.GetProperty("issue").GetProperty("id").GetString()!,
                Text(node.GetProperty("issue"), "identifier") ?? "",
                UserName(node),
                Text(node, "url") ?? "",
                node.GetProperty("createdAt").GetDateTimeOffset(),
                Text(node, "body") ?? ""))];
    }

    public async Task<LinearIssueState?> CreateIssueAsync(
        string token,
        string teamKey,
        string title,
        string description,
        string? project,
        string? milestone,
        string? parentId,
        int priority,
        string[]? labels,
        CancellationToken ct)
    {
        var teamId = await ResolveTeamIdAsync(token, teamKey, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Linear team '{teamKey}' was not found.");

        string? projectId = null;
        string? milestoneId = null;
        if (!string.IsNullOrWhiteSpace(project))
        {
            var projectState = await ReadProjectAsync(token, project, ct).ConfigureAwait(false);
            if (projectState is not null)
            {
                projectId = projectState.ProjectId;
                if (!string.IsNullOrWhiteSpace(milestone))
                {
                    milestoneId = projectState.Milestones
                        .FirstOrDefault(m => string.Equals(m.Name, milestone, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(m.Id, milestone, StringComparison.OrdinalIgnoreCase))?.Id;
                }
            }
        }

        string? resolvedParentId = null;
        if (!string.IsNullOrWhiteSpace(parentId))
        {
            var parentIssue = await ReadIssueAsync(token, parentId, ct).ConfigureAwait(false);
            resolvedParentId = parentIssue?.Id ?? parentId;
        }

        string[]? labelIds = null;
        if (labels is { Length: > 0 })
        {
            labelIds = await ResolveLabelIdsAsync(token, labels, ct).ConfigureAwait(false);
        }

        using var document = await QueryAsync(token, IssueCreateMutation, Variables(writer =>
        {
            writer.WriteStartObject("input");
            writer.WriteString("teamId", teamId);
            writer.WriteString("title", title);
            if (!string.IsNullOrEmpty(description)) { writer.WriteString("description", description); }
            if (priority > 0) { writer.WriteNumber("priority", priority); }
            if (projectId is not null) { writer.WriteString("projectId", projectId); }
            if (milestoneId is not null) { writer.WriteString("projectMilestoneId", milestoneId); }
            if (resolvedParentId is not null) { writer.WriteString("parentId", resolvedParentId); }
            if (labelIds is { Length: > 0 })
            {
                writer.WriteStartArray("labelIds");
                foreach (var labelId in labelIds) { writer.WriteStringValue(labelId); }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }), ct).ConfigureAwait(false);

        var created = document.RootElement.GetProperty("data").GetProperty("issueCreate");
        return created.TryGetProperty("issue", out var node) && node.ValueKind == JsonValueKind.Object ? Issue(node) : null;
    }

    public async Task<LinearIssueState?> UpdateIssueStateAsync(string token, string issueIdOrIdentifier, string statusName, CancellationToken ct)
    {
        using var issueDoc = await QueryAsync(token, IssueByIdQuery, Variables(w => w.WriteString("id", issueIdOrIdentifier)), ct).ConfigureAwait(false);
        var issueNode = issueDoc.RootElement.GetProperty("data").GetProperty("issue");
        if (issueNode.ValueKind != JsonValueKind.Object) { return null; }

        var issueUuid = issueNode.GetProperty("id").GetString()!;
        string? stateId = null;
        if (issueNode.TryGetProperty("team", out var team)
            && team.TryGetProperty("states", out var states)
            && states.TryGetProperty("nodes", out var stateNodes)
            && stateNodes.ValueKind == JsonValueKind.Array)
        {
            foreach (var state in stateNodes.EnumerateArray())
            {
                if (string.Equals(Text(state, "name"), statusName, StringComparison.OrdinalIgnoreCase))
                {
                    stateId = Text(state, "id");
                    break;
                }
            }
        }

        if (stateId is null)
        {
            throw new InvalidOperationException($"Workflow state '{statusName}' was not found for issue '{issueIdOrIdentifier}'.");
        }

        using var updateDoc = await QueryAsync(token, IssueUpdateMutation, Variables(writer =>
        {
            writer.WriteString("id", issueUuid);
            writer.WriteStartObject("input");
            writer.WriteString("stateId", stateId);
            writer.WriteEndObject();
        }), ct).ConfigureAwait(false);

        var updated = updateDoc.RootElement.GetProperty("data").GetProperty("issueUpdate");
        return updated.TryGetProperty("issue", out var node) && node.ValueKind == JsonValueKind.Object ? Issue(node) : null;
    }

    public async Task<LinearIssueState?> UpdateIssueSpecAsync(
        string token,
        string issueIdOrIdentifier,
        string? title,
        string? description,
        string[]? addBlockedBy,
        CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        if (current is null) { return null; }

        LinearIssueState? latest = current;
        if (title is not null || description is not null)
        {
            using var updateDoc = await QueryAsync(token, IssueUpdateMutation, Variables(writer =>
            {
                writer.WriteString("id", current.Id);
                writer.WriteStartObject("input");
                if (title is not null) { writer.WriteString("title", title); }
                if (description is not null) { writer.WriteString("description", description); }
                writer.WriteEndObject();
            }), ct).ConfigureAwait(false);

            var updated = updateDoc.RootElement.GetProperty("data").GetProperty("issueUpdate");
            if (updated.TryGetProperty("issue", out var node) && node.ValueKind == JsonValueKind.Object)
            {
                latest = Issue(node);
            }
        }

        if (addBlockedBy is { Length: > 0 })
        {
            foreach (var blocker in addBlockedBy.Where(static b => !string.IsNullOrWhiteSpace(b)))
            {
                var blockerIssue = await ReadIssueAsync(token, blocker.Trim(), ct).ConfigureAwait(false);
                if (blockerIssue is null) { continue; }

                using var _ = await QueryAsync(token, IssueRelationCreateMutation, Variables(writer =>
                {
                    writer.WriteStartObject("input");
                    writer.WriteString("issueId", blockerIssue.Id);
                    writer.WriteString("relatedIssueId", current.Id);
                    writer.WriteString("type", "blocks");
                    writer.WriteEndObject();
                }), ct).ConfigureAwait(false);
            }

            latest = await ReadIssueAsync(token, current.Id, ct).ConfigureAwait(false) ?? latest;
        }

        return latest;
    }

    public async Task<LinearIssueState?> AssignIssueAsync(string token, string issueIdOrIdentifier, string? userOrAgent, CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        if (current is null) { return null; }

        string? assigneeId = null;
        if (!string.IsNullOrWhiteSpace(userOrAgent))
        {
            assigneeId = await ResolveUserIdAsync(token, userOrAgent.Trim(), ct).ConfigureAwait(false);
        }

        using var updateDoc = await QueryAsync(token, IssueUpdateMutation, Variables(writer =>
        {
            writer.WriteString("id", current.Id);
            writer.WriteStartObject("input");
            if (assigneeId is null) { writer.WriteNull("assigneeId"); }
            else { writer.WriteString("assigneeId", assigneeId); }
            writer.WriteEndObject();
        }), ct).ConfigureAwait(false);

        var updated = updateDoc.RootElement.GetProperty("data").GetProperty("issueUpdate");
        return updated.TryGetProperty("issue", out var node) && node.ValueKind == JsonValueKind.Object ? Issue(node) : null;
    }

    public async Task<LinearCommentEntry?> CreateCommentAsync(string token, string issueIdOrIdentifier, string markdown, CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        var issueId = current?.Id ?? issueIdOrIdentifier;

        using var doc = await QueryAsync(token, CommentCreateMutation, Variables(writer =>
        {
            writer.WriteStartObject("input");
            writer.WriteString("issueId", issueId);
            writer.WriteString("body", markdown);
            writer.WriteEndObject();
        }), ct).ConfigureAwait(false);

        var created = doc.RootElement.GetProperty("data").GetProperty("commentCreate");
        if (!created.TryGetProperty("comment", out var node) || node.ValueKind != JsonValueKind.Object) { return null; }

        return new LinearCommentEntry
        {
            Id = Text(node, "id") ?? "",
            Author = UserName(node),
            Body = Text(node, "body") ?? markdown,
            Url = Text(node, "url") ?? "",
            CreatedAt = node.TryGetProperty("createdAt", out var at) && at.ValueKind == JsonValueKind.String
                ? at.GetDateTimeOffset()
                : DateTimeOffset.MinValue,
        };
    }

    public async Task<LinearMilestoneSummary?> EnsureProjectMilestoneAsync(
        string token,
        string projectSlugOrId,
        string name,
        string description,
        CancellationToken ct)
    {
        var project = await ReadProjectAsync(token, projectSlugOrId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Linear project '{projectSlugOrId}' was not found.");

        var existing = project.Milestones.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { return existing; }

        using var doc = await QueryAsync(token, ProjectMilestoneCreateMutation, Variables(writer =>
        {
            writer.WriteStartObject("input");
            writer.WriteString("projectId", project.ProjectId);
            writer.WriteString("name", name);
            if (!string.IsNullOrEmpty(description)) { writer.WriteString("description", description); }
            writer.WriteEndObject();
        }), ct).ConfigureAwait(false);

        var created = doc.RootElement.GetProperty("data").GetProperty("projectMilestoneCreate");
        if (!created.TryGetProperty("projectMilestone", out var node) || node.ValueKind != JsonValueKind.Object) { return null; }
        return Milestone(node);
    }

    public async Task<LinearIssueState?> ReadIssueAsync(string token, string issueIdOrIdentifier, CancellationToken ct)
    {
        using var doc = await QueryAsync(token, IssueByIdQuery, Variables(w => w.WriteString("id", issueIdOrIdentifier)), ct).ConfigureAwait(false);
        if (!doc.RootElement.GetProperty("data").TryGetProperty("issue", out var node) || node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return Issue(node);
    }

    public async Task<LinearProjectState?> ReadProjectAsync(string token, string projectSlugOrId, CancellationToken ct)
    {
        using var doc = await QueryAsync(token, ProjectsListQuery, variables: null, ct).ConfigureAwait(false);
        var nodes = doc.RootElement.GetProperty("data").GetProperty("projects").GetProperty("nodes");
        foreach (var node in nodes.EnumerateArray())
        {
            var id = Text(node, "id") ?? "";
            var slug = Text(node, "slugId") ?? "";
            var name = Text(node, "name") ?? "";
            if (!string.Equals(id, projectSlugOrId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(slug, projectSlugOrId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, projectSlugOrId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var milestones = node.TryGetProperty("projectMilestones", out var ms) && ms.TryGetProperty("nodes", out var msNodes) && msNodes.ValueKind == JsonValueKind.Array
                ? msNodes.EnumerateArray().Select(Milestone).ToArray()
                : [];
            var issues = node.TryGetProperty("issues", out var iss) && iss.TryGetProperty("nodes", out var issNodes) && issNodes.ValueKind == JsonValueKind.Array
                ? issNodes.EnumerateArray().Select(static n => Issue(n).ToSummary()).ToArray()
                : [];
            string? teamKey = node.TryGetProperty("teams", out var teams) && teams.TryGetProperty("nodes", out var teamNodes) && teamNodes.ValueKind == JsonValueKind.Array
                ? teamNodes.EnumerateArray().Select(static t => Text(t, "key")).FirstOrDefault(static k => !string.IsNullOrWhiteSpace(k))
                : null;

            return new LinearProjectState
            {
                ProjectId = id,
                Slug = slug.Length > 0 ? slug : projectSlugOrId,
                Name = name,
                Description = Text(node, "description") ?? "",
                TeamKey = teamKey,
                Url = Text(node, "url") ?? "",
                Milestones = milestones,
                Issues = issues,
                UpdatedAt = node.TryGetProperty("updatedAt", out var upd) && upd.ValueKind == JsonValueKind.String ? upd.GetDateTimeOffset() : null,
            };
        }

        return null;
    }

    public async Task<LinearTeamState?> ReadTeamAsync(string token, string teamKey, CancellationToken ct)
    {
        using var doc = await QueryAsync(token, TeamWithIssuesQuery, Variables(w => w.WriteString("key", teamKey)), ct).ConfigureAwait(false);
        var nodes = doc.RootElement.GetProperty("data").GetProperty("teams").GetProperty("nodes");
        var node = nodes.EnumerateArray().FirstOrDefault();
        if (node.ValueKind != JsonValueKind.Object) { return null; }

        var projects = node.TryGetProperty("projects", out var proj) && proj.TryGetProperty("nodes", out var projNodes) && projNodes.ValueKind == JsonValueKind.Array
            ? projNodes.EnumerateArray().Select(static p => Text(p, "slugId") ?? Text(p, "name") ?? "").Where(static s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray()
            : [];
        var issues = node.TryGetProperty("issues", out var iss) && iss.TryGetProperty("nodes", out var issNodes) && issNodes.ValueKind == JsonValueKind.Array
            ? issNodes.EnumerateArray().Select(static n => Issue(n).ToSummary()).ToArray()
            : [];

        return new LinearTeamState
        {
            TeamId = Text(node, "id") ?? "",
            Key = Text(node, "key") ?? teamKey,
            Name = Text(node, "name") ?? teamKey,
            OrganizationId = Nested(node, "organization", "id") ?? "",
            OrganizationName = Nested(node, "organization", "name") ?? "",
            ProjectSlugs = projects,
            Issues = issues,
        };
    }

    public async Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct)
    {
        try
        {
            using var document = await QueryAsync(token, WebhookCreate, Variables(writer =>
            {
                writer.WriteStartObject("input");
                writer.WriteString("url", url.AbsoluteUri);
                writer.WriteString("secret", secret);
                writer.WriteString("label", "IntoChat");
                writer.WriteBoolean("allPublicTeams", true);
                writer.WriteStartArray("resourceTypes");
                writer.WriteStringValue("Issue");
                writer.WriteStringValue("Comment");
                writer.WriteEndArray();
                writer.WriteEndObject();
            }), ct).ConfigureAwait(false);
            var created = document.RootElement.GetProperty("data").GetProperty("webhookCreate");
            return created.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True
                && created.TryGetProperty("webhook", out var webhook) && webhook.ValueKind == JsonValueKind.Object ? Text(webhook, "id") : null;
        }
        catch (LinearAccessDeniedException) { return null; }
    }

    public async Task<bool> UpdateWebhookAsync(string token, string webhookId, Uri url, string secret, CancellationToken ct)
    {
        try
        {
            using var document = await QueryAsync(token, WebhookUpdate, Variables(writer =>
            {
                writer.WriteString("id", webhookId);
                writer.WriteStartObject("input");
                writer.WriteString("url", url.AbsoluteUri);
                writer.WriteString("secret", secret);
                writer.WriteEndObject();
            }), ct).ConfigureAwait(false);
            return document.RootElement.GetProperty("data").GetProperty("webhookUpdate").TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True;
        }
        catch (HttpRequestException) { return false; }
    }

    public async Task DeleteWebhookAsync(string token, string webhookId, CancellationToken ct)
    {
        try
        {
            using var _ = await QueryAsync(token, WebhookDelete, Variables(writer => writer.WriteString("id", webhookId)), ct).ConfigureAwait(false);
        }
        catch (HttpRequestException error)
        {
            // Already gone on Linear's side: nothing is left to delete.
            DigitalBrain.Log.Swallow.LogSwallowed(global::Microsoft.Extensions.Logging.Abstractions.NullLogger<LinearApi>.Instance, error, "deleting a Linear webhook that is already gone");
        }
    }

    public async Task<LinearRevokeResult> RevokeAsync(string clientId, string? clientSecret, string accessToken, string? refreshToken, Func<Task> refreshRevoked, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        var revoke = new Uri(options.Value.ApiUrl, "/oauth/revoke");
        // The refresh token first: it is what keeps the grant alive once the access token has expired.
        var revokedRefresh = false;
        if (refreshToken is { Length: > 0 })
        {
            if (await RevokeOneAsync(revoke, clientId, clientSecret, refreshToken, "refresh_token", ct).ConfigureAwait(false) == LinearRevocation.Failed)
            {
                return new(LinearRevocation.Failed, RefreshRevoked: false);
            }

            await refreshRevoked().ConfigureAwait(false);
            revokedRefresh = true;
        }

        return new(await RevokeOneAsync(revoke, clientId, clientSecret, accessToken, "access_token", ct).ConfigureAwait(false), revokedRefresh);
    }

    private async Task<LinearRevocation> RevokeOneAsync(Uri revoke, string clientId, string? clientSecret, string token, string hint, CancellationToken ct)
    {
        try
        {
            List<KeyValuePair<string, string>> form = [new("token", token), new("token_type_hint", hint), new("client_id", clientId)];
            if (clientSecret is { Length: > 0 }) { form.Add(new("client_secret", clientSecret)); }
            using var request = new HttpRequestMessage(HttpMethod.Post, revoke) { Content = new FormUrlEncodedContent(form) };
            using var response = await egress.Client(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) { return LinearRevocation.Revoked; }
            if (response.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)) { return LinearRevocation.Failed; }
            return TokenNotHeld(response.StatusCode, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) ? LinearRevocation.Revoked : LinearRevocation.Failed;
        }
        catch (HttpRequestException) { return LinearRevocation.Failed; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return LinearRevocation.Failed; }
    }

    internal const string TokenNotFound = "Token not found";

    internal static bool TokenNotHeld(HttpStatusCode status, string body)
    {
        string? code;
        int properties;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object) { return false; }
            properties = document.RootElement.EnumerateObject().Count();
            code = document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
        }
        catch (JsonException) { return false; }

        return code switch
        {
            TokenNotFound => properties == 1 && status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized,
            "invalid_grant" or "invalid_token" => status == HttpStatusCode.BadRequest,
            _ => false,
        };
    }

    internal static LinearIssueState Issue(JsonElement node)
    {
        string[] labels = node.TryGetProperty("labels", out var lbls)
            && lbls.TryGetProperty("nodes", out var lblNodes)
            && lblNodes.ValueKind == JsonValueKind.Array
            ? [.. lblNodes.EnumerateArray().Select(static l => Text(l, "name")).Where(static n => !string.IsNullOrWhiteSpace(n)).Select(static n => n!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)]
            : [];

        LinearCommentEntry[] comments = node.TryGetProperty("comments", out var cmts)
            && cmts.TryGetProperty("nodes", out var cmtNodes)
            && cmtNodes.ValueKind == JsonValueKind.Array
            ? [.. cmtNodes.EnumerateArray().Select(static c => new LinearCommentEntry
            {
                Id = Text(c, "id") ?? "",
                Author = UserName(c),
                Body = Text(c, "body") ?? "",
                Url = Text(c, "url") ?? "",
                CreatedAt = c.TryGetProperty("createdAt", out var cat) && cat.ValueKind == JsonValueKind.String ? cat.GetDateTimeOffset() : DateTimeOffset.MinValue,
            })]
            : [];

        return new LinearIssueState
        {
            Id = node.GetProperty("id").GetString()!,
            Identifier = Text(node, "identifier") ?? "",
            Title = Text(node, "title") ?? "",
            Description = Text(node, "description") ?? "",
            Url = Text(node, "url") ?? "",
            Status = Nested(node, "state", "name") ?? "",
            Priority = node.TryGetProperty("priority", out var priority) && priority.ValueKind == JsonValueKind.Number ? (int)priority.GetDouble() : 0,
            Assignee = Nested(node, "assignee", "displayName") ?? Nested(node, "assignee", "name"),
            Team = Nested(node, "team", "key"),
            Project = Nested(node, "project", "slugId") ?? Nested(node, "project", "name"),
            Milestone = Nested(node, "projectMilestone", "name"),
            ParentId = Nested(node, "parent", "identifier"),
            Labels = labels,
            Blocks = RelationIdentifiers(node, "relations", "relatedIssue") ?? [],
            BlockedBy = RelationIdentifiers(node, "inverseRelations", "issue") ?? [],
            Comments = comments,
            CreatedAt = node.TryGetProperty("createdAt", out var created) && created.ValueKind == JsonValueKind.String ? created.GetDateTimeOffset() : null,
            UpdatedAt = node.TryGetProperty("updatedAt", out var updated) && updated.ValueKind == JsonValueKind.String ? updated.GetDateTimeOffset() : DateTimeOffset.MinValue,
        };
    }

    internal static string[]? RelationIdentifiers(JsonElement node, string relationField, string targetIssueField)
    {
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(relationField, out var container))
        {
            return null;
        }

        JsonElement items;
        if (container.ValueKind == JsonValueKind.Object
            && container.TryGetProperty("nodes", out var nodes)
            && nodes.ValueKind == JsonValueKind.Array)
        {
            items = nodes;
        }
        else if (container.ValueKind == JsonValueKind.Array)
        {
            items = container;
        }
        else
        {
            return null;
        }

        List<string>? identifiers = null;
        HashSet<string>? seen = null;
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { continue; }
            var type = Text(item, "type");
            if (!string.Equals(type, "blocks", StringComparison.OrdinalIgnoreCase)) { continue; }
            var identifier = Nested(item, targetIssueField, "identifier");
            if (string.IsNullOrWhiteSpace(identifier)) { continue; }
            var clean = identifier.Trim();
            seen ??= new HashSet<string>(StringComparer.Ordinal);
            if (seen.Add(clean))
            {
                identifiers ??= [];
                identifiers.Add(clean);
            }
        }

        return identifiers is { Count: > 0 } ? [.. identifiers] : null;
    }

    internal static string AuthorizationOf(string token)
        => token.StartsWith("lin_api_", StringComparison.Ordinal) ? token : "Bearer " + token;

    private async Task<string?> ResolveTeamIdAsync(string token, string teamKey, CancellationToken ct)
    {
        using var doc = await QueryAsync(token, TeamsByKeyQuery, Variables(w => w.WriteString("key", teamKey)), ct).ConfigureAwait(false);
        var nodes = doc.RootElement.GetProperty("data").GetProperty("teams").GetProperty("nodes");
        var first = nodes.EnumerateArray().FirstOrDefault();
        return first.ValueKind == JsonValueKind.Object ? Text(first, "id") : null;
    }

    private async Task<string[]?> ResolveLabelIdsAsync(string token, string[] labels, CancellationToken ct)
    {
        using var doc = await QueryAsync(token, IssueLabelsQuery, variables: null, ct).ConfigureAwait(false);
        var nodes = doc.RootElement.GetProperty("data").GetProperty("issueLabels").GetProperty("nodes");
        var wanted = labels.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) { return null; }

        var ids = new List<string>();
        foreach (var node in nodes.EnumerateArray())
        {
            if (Text(node, "name") is { } name && wanted.Contains(name) && Text(node, "id") is { } id)
            {
                ids.Add(id);
            }
        }

        return ids.Count > 0 ? [.. ids] : null;
    }

    private async Task<string?> ResolveUserIdAsync(string token, string userOrAgent, CancellationToken ct)
    {
        using var doc = await QueryAsync(token, UsersQuery, variables: null, ct).ConfigureAwait(false);
        var nodes = doc.RootElement.GetProperty("data").GetProperty("users").GetProperty("nodes");
        foreach (var node in nodes.EnumerateArray())
        {
            if (string.Equals(Text(node, "id"), userOrAgent, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Text(node, "name"), userOrAgent, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Text(node, "displayName"), userOrAgent, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Text(node, "email"), userOrAgent, StringComparison.OrdinalIgnoreCase))
            {
                return Text(node, "id");
            }
        }

        return null;
    }

    private static LinearMilestoneSummary Milestone(JsonElement node) => new()
    {
        Id = Text(node, "id") ?? "",
        Name = Text(node, "name") ?? "",
        Description = Text(node, "description") ?? "",
        TargetDate = node.TryGetProperty("targetDate", out var target) && target.ValueKind == JsonValueKind.String && target.TryGetDateTimeOffset(out var dt) ? dt : null,
        SortOrder = node.TryGetProperty("sortOrder", out var sort) && sort.ValueKind == JsonValueKind.Number ? (int)sort.GetDouble() : 0,
    };

    private static string Since(DateTimeOffset since)
        => Variables(writer => writer.WriteString("since", since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)));

    // A GraphQL variables object, written with Utf8JsonWriter (no reflection).
    private static string Variables(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private async Task<JsonDocument> QueryAsync(string token, string query, string? variables, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var client = egress.Client(HttpClientName);
        var body = new StringBuilder("{\"query\":").Append(JsonSerializer.Serialize(query, LinearJson.Default.String));
        if (variables is not null) { body.Append(",\"variables\":").Append(variables); }

        body.Append('}');
        using var request = new HttpRequestMessage(HttpMethod.Post, options.Value.ApiUrl)
        {
            Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Authorization", AuthorizationOf(token));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new LinearAccessDeniedException("Linear refused the credential. Connect Linear again.");
        }

        response.EnsureSuccessStatusCode();
        var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false));
        if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
        {
            var authentication = errors.EnumerateArray().Any(static error =>
                error.TryGetProperty("extensions", out var extensions) && Text(extensions, "code") is "AUTHENTICATION_ERROR" or "FORBIDDEN");
            document.Dispose();
            if (authentication) { throw new LinearAccessDeniedException("Linear refused the credential. Connect Linear again."); }
            throw new HttpRequestException("Linear answered the query with errors.");
        }

        return document;
    }

    private static string UserName(JsonElement node)
        => node.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object
            ? Text(user, "displayName") ?? Text(user, "name") ?? ""
            : "";

    private static string? Text(JsonElement value, string name)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String ? found.GetString() : null;

    private static string? Nested(JsonElement value, string parent, string name)
        => value.TryGetProperty(parent, out var found) && found.ValueKind == JsonValueKind.Object ? Text(found, name) : null;
}
