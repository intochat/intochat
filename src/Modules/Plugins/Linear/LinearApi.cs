using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
    Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct);
    Task<bool> UpdateWebhookAsync(string token, string webhookId, Uri url, string secret, CancellationToken ct);
    Task DeleteWebhookAsync(string token, string webhookId, CancellationToken ct);
    Task<LinearRevokeResult> RevokeAsync(string clientId, string? clientSecret, string accessToken, string? refreshToken, Func<Task> refreshRevoked, CancellationToken ct);

    Task<LinearIssueState?> CreateIssueAsync(
        string token, string teamKey, string title, string description, string? project,
        string? milestone, string? parentId, int priority, string[]? labels, CancellationToken ct);
    Task<LinearIssueState?> UpdateIssueStateAsync(string token, string issueIdOrIdentifier, string statusName, CancellationToken ct);
    Task<LinearIssueState?> UpdateIssueSpecAsync(string token, string issueIdOrIdentifier, string? title, string? description, string[]? addBlockedBy, CancellationToken ct);
    Task<LinearIssueState?> AssignIssueAsync(string token, string issueIdOrIdentifier, string? userOrAgent, CancellationToken ct);
    Task<LinearCommentEntry?> CreateCommentAsync(string token, string issueIdOrIdentifier, string markdown, CancellationToken ct);
    Task<LinearMilestoneSummary?> EnsureProjectMilestoneAsync(string token, string projectSlugOrId, string name, string description, CancellationToken ct);
    Task<LinearIssueState?> ReadIssueAsync(string token, string issueIdOrIdentifier, CancellationToken ct);
    Task<LinearProjectState?> ReadProjectAsync(string token, string projectSlugOrId, CancellationToken ct);
    Task<LinearTeamState?> ReadTeamAsync(string token, string teamKey, CancellationToken ct);
}

internal readonly record struct LinearRevokeResult(LinearRevocation Outcome, bool RefreshRevoked);

internal enum LinearRevocation { Revoked, Failed, NoClient, NotGrantOwner

}

internal sealed partial class LinearApi(IEgress egress, IOptions<LinearOptions> options, ILogger<LinearApi>? logger = null) : ILinearApi
{
    public const string Host = "api.linear.app";
    public const string HttpClientName = "IntoChat.OS.Linear";
    internal const int Page = 100;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearApi>.Instance;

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
            nodes { id key name }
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

    private const string IssueRelationCreateMutation = "mutation($input: IssueRelationCreateInput!) { issueRelationCreate(input: $input) { success } }";
    private const string CommentCreateMutation = "mutation($input: CommentCreateInput!) { commentCreate(input: $input) { success comment { id body url createdAt user { name displayName } } } }";
    private const string ProjectMilestoneCreateMutation = "mutation($input: ProjectMilestoneCreateInput!) { projectMilestoneCreate(input: $input) { success projectMilestone { id name description targetDate sortOrder } } }";
    private const string WebhookCreate = "mutation($input: WebhookCreateInput!) { webhookCreate(input: $input) { success webhook { id } } }";
    private const string WebhookUpdate = "mutation($id: String!, $input: WebhookUpdateInput!) { webhookUpdate(id: $id, input: $input) { success } }";
    private const string WebhookDelete = "mutation($id: String!) { webhookDelete(id: $id) { success } }";

    public async Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct)
    {
        var data = await QueryAsync(token, IdentityQuery, LinearJson.Default.GraphQlResponseIdentityData, ct).ConfigureAwait(false);
        return new LinearIdentity(
            data.Organization.Id,
            data.Organization.Name ?? "",
            data.Organization.UrlKey ?? "",
            data.Viewer.BestName);
    }

    public async Task<LinearIssueState[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        var collected = new List<LinearIssueState>();
        var sinceIso = since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string? after = null;

        for (var page = 0; page < 20; page++)
        {
            var data = await QueryAsync(
                token, IssuesQuery, new SinceAfterVars(sinceIso, after),
                LinearJson.Default.GraphQlRequestSinceAfterVars,
                LinearJson.Default.GraphQlResponseIssuesData, ct).ConfigureAwait(false);

            if (data.Issues.Nodes is { Length: > 0 } nodes)
            {
                collected.AddRange(nodes.Select(static n => n.ToDomainState()));
            }

            if (data.Issues.PageInfo is not { HasNextPage: true, EndCursor.Length: > 0 } info)
            {
                break;
            }

            after = info.EndCursor;
        }

        return [.. collected];
    }

    public async Task<LinearComment[]> ListCommentsCreatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        var sinceIso = since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        var data = await QueryAsync(
            token, CommentsQuery, new SinceAfterVars(sinceIso),
            LinearJson.Default.GraphQlRequestSinceAfterVars,
            LinearJson.Default.GraphQlResponseCommentsData, ct).ConfigureAwait(false);

        return data.Comments.Nodes is { Length: > 0 } nodes
            ? [.. nodes
                .Where(static n => n.Issue?.Id is { Length: > 0 } && n.Id is { Length: > 0 })
                .Select(static n => new LinearComment(
                    n.Id!,
                    n.Issue!.Id!,
                    n.Issue.Identifier ?? "",
                    n.User?.BestName ?? "",
                    n.Url ?? "",
                    n.CreatedAt ?? DateTimeOffset.MinValue,
                    n.Body ?? ""))]
            : [];
    }

    public async Task<LinearIssueState?> CreateIssueAsync(
        string token, string teamKey, string title, string description, string? project,
        string? milestone, string? parentId, int priority, string[]? labels, CancellationToken ct)
    {
        var teamId = await ResolveTeamIdAsync(token, teamKey, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Linear team '{teamKey}' was not found.");

        string? projectId = null;
        string? milestoneId = null;
        if (!string.IsNullOrWhiteSpace(project) && await ReadProjectAsync(token, project, ct).ConfigureAwait(false) is { } projectState)
        {
            projectId = projectState.ProjectId;
            if (!string.IsNullOrWhiteSpace(milestone))
            {
                milestoneId = projectState.Milestones
                    .FirstOrDefault(m => string.Equals(m.Name, milestone, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.Id, milestone, StringComparison.OrdinalIgnoreCase))?.Id;
            }
        }

        string? resolvedParentId = null;
        if (!string.IsNullOrWhiteSpace(parentId))
        {
            resolvedParentId = (await ReadIssueAsync(token, parentId, ct).ConfigureAwait(false))?.Id ?? parentId;
        }

        var labelIds = labels is { Length: > 0 } ? await ResolveLabelIdsAsync(token, labels, ct).ConfigureAwait(false) : null;
        var input = new IssueCreateInput(
            TeamId: teamId,
            Title: title,
            Description: string.IsNullOrEmpty(description) ? null : description,
            Priority: priority > 0 ? priority : null,
            ProjectId: projectId,
            ProjectMilestoneId: milestoneId,
            ParentId: resolvedParentId,
            LabelIds: labelIds);

        var data = await QueryAsync(
            token, IssueCreateMutation, new InputVars<IssueCreateInput>(input),
            LinearJson.Default.GraphQlRequestInputVarsIssueCreateInput,
            LinearJson.Default.GraphQlResponseIssueCreateData, ct).ConfigureAwait(false);

        return data.IssueCreate.Issue?.ToDomainState();
    }

    public async Task<LinearIssueState?> UpdateIssueStateAsync(string token, string issueIdOrIdentifier, string statusName, CancellationToken ct)
    {
        var issueData = await QueryAsync(
            token, IssueByIdQuery, new IdVars(issueIdOrIdentifier),
            LinearJson.Default.GraphQlRequestIdVars,
            LinearJson.Default.GraphQlResponseIssueByIdData, ct).ConfigureAwait(false);

        if (issueData.Issue is not { } issueNode) { return null; }

        var stateId = issueNode.Team?.States?.Nodes?
            .FirstOrDefault(s => string.Equals(s.Name, statusName, StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new InvalidOperationException($"Workflow state '{statusName}' was not found for issue '{issueIdOrIdentifier}'.");

        var updated = await QueryAsync(
            token, IssueUpdateMutation, new IdInputVars<IssueStateUpdateInput>(issueNode.Id, new IssueStateUpdateInput(stateId)),
            LinearJson.Default.GraphQlRequestIdInputVarsIssueStateUpdateInput,
            LinearJson.Default.GraphQlResponseIssueUpdateData, ct).ConfigureAwait(false);

        return updated.IssueUpdate.Issue?.ToDomainState();
    }

    public async Task<LinearIssueState?> UpdateIssueSpecAsync(
        string token, string issueIdOrIdentifier, string? title, string? description, string[]? addBlockedBy, CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        if (current is null) { return null; }

        var latest = current;
        if (title is not null || description is not null)
        {
            var updated = await QueryAsync(
                token, IssueUpdateMutation, new IdInputVars<IssueSpecUpdateInput>(current.Id, new IssueSpecUpdateInput(title, description)),
                LinearJson.Default.GraphQlRequestIdInputVarsIssueSpecUpdateInput,
                LinearJson.Default.GraphQlResponseIssueUpdateData, ct).ConfigureAwait(false);
            latest = updated.IssueUpdate.Issue?.ToDomainState() ?? latest;
        }

        if (addBlockedBy is { Length: > 0 })
        {
            foreach (var blocker in addBlockedBy.Where(static b => !string.IsNullOrWhiteSpace(b)))
            {
                if (await ReadIssueAsync(token, blocker.Trim(), ct).ConfigureAwait(false) is not { } blockerIssue) { continue; }
                await QueryAsync(
                    token, IssueRelationCreateMutation,
                    new InputVars<IssueRelationCreateInput>(new IssueRelationCreateInput(blockerIssue.Id, current.Id, "blocks")),
                    LinearJson.Default.GraphQlRequestInputVarsIssueRelationCreateInput,
                    LinearJson.Default.GraphQlResponseIssueRelationCreateData, ct).ConfigureAwait(false);
            }

            latest = await ReadIssueAsync(token, current.Id, ct).ConfigureAwait(false) ?? latest;
        }

        return latest;
    }

    public async Task<LinearIssueState?> AssignIssueAsync(string token, string issueIdOrIdentifier, string? userOrAgent, CancellationToken ct)
    {
        var current = await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false);
        if (current is null) { return null; }

        var assigneeId = !string.IsNullOrWhiteSpace(userOrAgent)
            ? await ResolveUserIdAsync(token, userOrAgent.Trim(), ct).ConfigureAwait(false)
            : null;

        var updated = await QueryAsync(
            token, IssueUpdateMutation, new IdInputVars<IssueAssigneeInput>(current.Id, new IssueAssigneeInput(assigneeId)),
            LinearJson.Default.GraphQlRequestIdInputVarsIssueAssigneeInput,
            LinearJson.Default.GraphQlResponseIssueUpdateData, ct).ConfigureAwait(false);

        return updated.IssueUpdate.Issue?.ToDomainState();
    }

    public async Task<LinearCommentEntry?> CreateCommentAsync(string token, string issueIdOrIdentifier, string markdown, CancellationToken ct)
    {
        var issueId = (await ReadIssueAsync(token, issueIdOrIdentifier, ct).ConfigureAwait(false))?.Id ?? issueIdOrIdentifier;
        var data = await QueryAsync(
            token, CommentCreateMutation, new InputVars<CommentCreateInput>(new CommentCreateInput(issueId, markdown)),
            LinearJson.Default.GraphQlRequestInputVarsCommentCreateInput,
            LinearJson.Default.GraphQlResponseCommentCreateData, ct).ConfigureAwait(false);

        return data.CommentCreate.Comment?.ToEntry(markdown);
    }

    public async Task<LinearMilestoneSummary?> EnsureProjectMilestoneAsync(
        string token, string projectSlugOrId, string name, string description, CancellationToken ct)
    {
        var project = await ReadProjectAsync(token, projectSlugOrId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Linear project '{projectSlugOrId}' was not found.");

        if (project.Milestones.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            return existing;
        }

        var data = await QueryAsync(
            token, ProjectMilestoneCreateMutation,
            new InputVars<MilestoneCreateInput>(new MilestoneCreateInput(project.ProjectId, name, string.IsNullOrEmpty(description) ? null : description)),
            LinearJson.Default.GraphQlRequestInputVarsMilestoneCreateInput,
            LinearJson.Default.GraphQlResponseMilestoneCreateData, ct).ConfigureAwait(false);

        return data.ProjectMilestoneCreate.ProjectMilestone?.ToSummary();
    }

    public async Task<LinearIssueState?> ReadIssueAsync(string token, string issueIdOrIdentifier, CancellationToken ct)
    {
        var data = await QueryAsync(
            token, IssueByIdQuery, new IdVars(issueIdOrIdentifier),
            LinearJson.Default.GraphQlRequestIdVars,
            LinearJson.Default.GraphQlResponseIssueByIdData, ct).ConfigureAwait(false);
        return data.Issue?.ToDomainState();
    }

    public async Task<LinearProjectState?> ReadProjectAsync(string token, string projectSlugOrId, CancellationToken ct)
    {
        var data = await QueryAsync(token, ProjectsListQuery, LinearJson.Default.GraphQlResponseProjectsData, ct).ConfigureAwait(false);
        var node = data.Projects.Nodes?.FirstOrDefault(n =>
            string.Equals(n.Id, projectSlugOrId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.SlugId, projectSlugOrId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Name, projectSlugOrId, StringComparison.OrdinalIgnoreCase));

        if (node is null) { return null; }

        return new LinearProjectState
        {
            ProjectId = node.Id ?? "",
            Slug = !string.IsNullOrEmpty(node.SlugId) ? node.SlugId : projectSlugOrId,
            Name = node.Name ?? "",
            Description = node.Description ?? "",
            TeamKey = node.Teams?.Nodes?.Select(static t => t.Key).FirstOrDefault(static k => !string.IsNullOrWhiteSpace(k)),
            Url = node.Url ?? "",
            Milestones = node.ProjectMilestones?.Nodes is { Length: > 0 } ms ? [.. ms.Select(static m => m.ToSummary())] : [],
            Issues = node.Issues?.Nodes is { Length: > 0 } iss ? [.. iss.Select(static i => i.ToDomainState().ToSummary())] : [],
            UpdatedAt = node.UpdatedAt,
        };
    }

    public async Task<LinearTeamState?> ReadTeamAsync(string token, string teamKey, CancellationToken ct)
    {
        var data = await QueryAsync(
            token, TeamWithIssuesQuery, new KeyVars(teamKey),
            LinearJson.Default.GraphQlRequestKeyVars,
            LinearJson.Default.GraphQlResponseTeamsData, ct).ConfigureAwait(false);

        if (data.Teams.Nodes?.FirstOrDefault() is not { } node) { return null; }

        return new LinearTeamState
        {
            TeamId = node.Id ?? "",
            Key = node.Key ?? teamKey,
            Name = node.Name ?? teamKey,
            OrganizationId = node.Organization?.Id ?? "",
            OrganizationName = node.Organization?.Name ?? "",
            ProjectSlugs = node.Projects?.Nodes is { Length: > 0 } proj
                ? [.. proj.Select(static p => p.SlugId ?? p.Name ?? "").Where(static s => s.Length > 0).Distinct(StringComparer.Ordinal)]
                : [],
            Issues = node.Issues?.Nodes is { Length: > 0 } iss ? [.. iss.Select(static i => i.ToDomainState().ToSummary())] : [],
        };
    }

    public async Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct)
    {
        try
        {
            var input = new WebhookCreateInput(url.AbsoluteUri, secret, "IntoChat", AllPublicTeams: true, ["Issue", "Comment"]);
            var data = await QueryAsync(
                token, WebhookCreate, new InputVars<WebhookCreateInput>(input),
                LinearJson.Default.GraphQlRequestInputVarsWebhookCreateInput,
                LinearJson.Default.GraphQlResponseWebhookCreateData, ct).ConfigureAwait(false);
            return data.WebhookCreate.Success ? data.WebhookCreate.Webhook?.Id : null;
        }
        catch (LinearAccessDeniedException) { return null; }
    }

    public async Task<bool> UpdateWebhookAsync(string token, string webhookId, Uri url, string secret, CancellationToken ct)
    {
        try
        {
            var data = await QueryAsync(
                token, WebhookUpdate, new IdInputVars<WebhookUpdateInput>(webhookId, new WebhookUpdateInput(url.AbsoluteUri, secret)),
                LinearJson.Default.GraphQlRequestIdInputVarsWebhookUpdateInput,
                LinearJson.Default.GraphQlResponseWebhookUpdateData, ct).ConfigureAwait(false);
            return data.WebhookUpdate.Success;
        }
        catch (HttpRequestException) { return false; }
    }

    public async Task DeleteWebhookAsync(string token, string webhookId, CancellationToken ct)
    {
        try
        {
            await QueryAsync(
                token, WebhookDelete, new IdVars(webhookId),
                LinearJson.Default.GraphQlRequestIdVars,
                LinearJson.Default.GraphQlResponseWebhookDeleteData, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException error)
        {
            Warn_deleting_a_Linear_webhook_that_is_al(_logger, error);
        }
    }

    public async Task<LinearRevokeResult> RevokeAsync(string clientId, string? clientSecret, string accessToken, string? refreshToken, Func<Task> refreshRevoked, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        var revoke = new Uri(options.Value.ApiUrl, "/oauth/revoke");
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
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object) { return false; }
            var properties = document.RootElement.EnumerateObject().Count();
            var code = document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
            return code switch
            {
                TokenNotFound => properties == 1 && status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized,
                "invalid_grant" or "invalid_token" => status == HttpStatusCode.BadRequest,
                _ => false,
            };
        }
        catch (JsonException) { return false; }
    }

    internal static string AuthorizationOf(string token)
        => token.StartsWith("lin_api_", StringComparison.Ordinal) ? token : "Bearer " + token;

    private async Task<string?> ResolveTeamIdAsync(string token, string teamKey, CancellationToken ct)
    {
        var data = await QueryAsync(
            token, TeamsByKeyQuery, new KeyVars(teamKey),
            LinearJson.Default.GraphQlRequestKeyVars,
            LinearJson.Default.GraphQlResponseTeamsData, ct).ConfigureAwait(false);
        return data.Teams.Nodes?.FirstOrDefault()?.Id;
    }

    private async Task<string[]?> ResolveLabelIdsAsync(string token, string[] labels, CancellationToken ct)
    {
        var wanted = labels.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) { return null; }

        var data = await QueryAsync(token, IssueLabelsQuery, LinearJson.Default.GraphQlResponseLabelsData, ct).ConfigureAwait(false);
        var ids = data.IssueLabels.Nodes?
            .Where(n => n.Name is not null && wanted.Contains(n.Name) && n.Id is not null)
            .Select(static n => n.Id!)
            .ToArray();
        return ids is { Length: > 0 } ? ids : null;
    }

    private async Task<string?> ResolveUserIdAsync(string token, string userOrAgent, CancellationToken ct)
    {
        var data = await QueryAsync(token, UsersQuery, LinearJson.Default.GraphQlResponseUsersData, ct).ConfigureAwait(false);
        return data.Users.Nodes?.FirstOrDefault(n =>
            string.Equals(n.Id, userOrAgent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Name, userOrAgent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.DisplayName, userOrAgent, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Email, userOrAgent, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private Task<TData> QueryAsync<TData>(
        string token,
        string query,
        JsonTypeInfo<GraphQlResponse<TData>> responseTypeInfo,
        CancellationToken ct)
        => QueryAsync<EmptyVars, TData>(token, query, variables: null, LinearJson.Default.GraphQlRequestEmptyVars, responseTypeInfo, ct);

    private async Task<TData> QueryAsync<TVariables, TData>(
        string token,
        string query,
        TVariables? variables,
        JsonTypeInfo<GraphQlRequest<TVariables>> requestTypeInfo,
        JsonTypeInfo<GraphQlResponse<TData>> responseTypeInfo,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var payload = JsonSerializer.Serialize(new GraphQlRequest<TVariables>(query, variables), requestTypeInfo);
        using var request = ConnectorHttp.Request(
            HttpMethod.Post,
            options.Value.ApiUrl,
            new StringContent(payload, Encoding.UTF8, "application/json"),
            accept: "application/json",
            headers: headers => headers.TryAddWithoutValidation("Authorization", AuthorizationOf(token)));

        using var response = await egress.Client(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new LinearAccessDeniedException("Linear refused the credential. Connect Linear again.");
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var parsed = await JsonSerializer.DeserializeAsync(stream, responseTypeInfo, ct).ConfigureAwait(false)
            ?? throw new HttpRequestException("Linear returned an empty GraphQL response.");

        if (parsed.Errors is { Length: > 0 } errors)
        {
            if (errors.Any(static e => e.Extensions?.Code is "AUTHENTICATION_ERROR" or "FORBIDDEN"))
            {
                throw new LinearAccessDeniedException("Linear refused the credential. Connect Linear again.");
            }

            throw new HttpRequestException("Linear answered the query with errors.");
        }

        return parsed.Data ?? throw new HttpRequestException("Linear response contained no data.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "deleting a Linear webhook that is already gone")]
    private static partial void Warn_deleting_a_Linear_webhook_that_is_al(ILogger logger, Exception exception);
}
