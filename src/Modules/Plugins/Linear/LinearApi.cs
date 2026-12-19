using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Linear;

internal sealed record LinearIdentity(string OrganizationId, string OrganizationName, string UrlKey, string ViewerName);
internal sealed record LinearComment(string Id, string IssueId, string Identifier, string Author, string Url, DateTimeOffset CreatedAt, string Body = "");
internal sealed class LinearAccessDeniedException(string message) : Exception(message);
internal readonly record struct LinearRevokeResult(LinearRevocation Outcome, bool RefreshRevoked);
internal enum LinearRevocation { Revoked, Failed, NoClient, NotGrantOwner }

internal sealed partial class LinearApi(IEgress egress, IOptions<LinearOptions> options, ILogger<LinearApi>? logger = null)
{
    public const string Host = "api.linear.app";
    public const string HttpClientName = "IntoChat.OS.Linear";
    internal const int Page = 100;
    internal const string TokenNotFound = "Token not found";

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearApi>.Instance;

    public async Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct)
    {
        var data = await QueryAsync(token, LinearGraphQlQueries.IdentityQuery, PluginsCamelJsonContext.Default.GraphQlResponseIdentityData, ct).ConfigureAwait(false);
        return new LinearIdentity(data.Organization.Id, data.Organization.Name ?? "", data.Organization.UrlKey ?? "", data.Viewer.BestName);
    }

    public async Task<LinearIssueState[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        var collected = new List<LinearIssueState>();
        var sinceIso = since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string? after = null;
        for (var page = 0; page < 20; page++)
        {
            var data = await QueryAsync(token, LinearGraphQlQueries.IssuesQuery, new SinceAfterVars(sinceIso, after),
                PluginsCamelJsonContext.Default.GraphQlRequestSinceAfterVars, PluginsCamelJsonContext.Default.GraphQlResponseIssuesData, ct).ConfigureAwait(false);
            if (data.Issues.Nodes is { Length: > 0 } nodes) { collected.AddRange(nodes.Select(static n => n.ToDomainState())); }
            if (data.Issues.PageInfo is not { HasNextPage: true, EndCursor.Length: > 0 } info) { break; }
            after = info.EndCursor;
        }
        return [.. collected];
    }

    public async Task<LinearComment[]> ListCommentsCreatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        var sinceIso = since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        var data = await QueryAsync(token, LinearGraphQlQueries.CommentsQuery, new SinceAfterVars(sinceIso),
            PluginsCamelJsonContext.Default.GraphQlRequestSinceAfterVars, PluginsCamelJsonContext.Default.GraphQlResponseCommentsData, ct).ConfigureAwait(false);
        return data.Comments.Nodes is { Length: > 0 } nodes
            ? [.. nodes.Where(static n => n.Issue?.Id is { Length: > 0 } && n.Id is { Length: > 0 }).Select(static n => new LinearComment(n.Id!, n.Issue!.Id!, n.Issue.Identifier ?? "", n.User?.BestName ?? "", n.Url ?? "", n.CreatedAt ?? DateTimeOffset.MinValue, n.Body ?? ""))]
            : [];
    }

    public async Task<LinearIssueState?> ReadIssueAsync(string token, string issueIdOrIdentifier, CancellationToken ct)
    {
        var data = await QueryAsync(token, LinearGraphQlQueries.IssueByIdQuery, new IdVars(issueIdOrIdentifier),
            PluginsCamelJsonContext.Default.GraphQlRequestIdVars, PluginsCamelJsonContext.Default.GraphQlResponseIssueByIdData, ct).ConfigureAwait(false);
        return data.Issue?.ToDomainState();
    }

    public async Task<LinearProjectState?> ReadProjectAsync(string token, string projectSlugOrId, CancellationToken ct)
    {
        var data = await QueryAsync(token, LinearGraphQlQueries.ProjectsListQuery, PluginsCamelJsonContext.Default.GraphQlResponseProjectsData, ct).ConfigureAwait(false);
        var node = data.Projects.Nodes?.FirstOrDefault(n => string.Equals(n.Id, projectSlugOrId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.SlugId, projectSlugOrId, StringComparison.OrdinalIgnoreCase) || string.Equals(n.Name, projectSlugOrId, StringComparison.OrdinalIgnoreCase));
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
        var data = await QueryAsync(token, LinearGraphQlQueries.TeamWithIssuesQuery, new KeyVars(teamKey),
            PluginsCamelJsonContext.Default.GraphQlRequestKeyVars, PluginsCamelJsonContext.Default.GraphQlResponseTeamsData, ct).ConfigureAwait(false);
        if (data.Teams.Nodes?.FirstOrDefault() is not { } node) { return null; }
        return new LinearTeamState
        {
            TeamId = node.Id ?? "",
            Key = node.Key ?? teamKey,
            Name = node.Name ?? teamKey,
            OrganizationId = node.Organization?.Id ?? "",
            OrganizationName = node.Organization?.Name ?? "",
            ProjectSlugs = node.Projects?.Nodes is { Length: > 0 } proj ? [.. proj.Select(static p => p.SlugId ?? p.Name ?? "").Where(static s => s.Length > 0).Distinct(StringComparer.Ordinal)] : [],
            Issues = node.Issues?.Nodes is { Length: > 0 } iss ? [.. iss.Select(static i => i.ToDomainState().ToSummary())] : [],
        };
    }

    public async Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct)
    {
        try
        {
            var input = new WebhookCreateInput(url.AbsoluteUri, secret, "IntoChat", AllPublicTeams: true, ["Issue", "Comment"]);
            var data = await QueryAsync(token, LinearGraphQlQueries.WebhookCreate, new InputVars<WebhookCreateInput>(input),
                PluginsCamelJsonContext.Default.GraphQlRequestInputVarsWebhookCreateInput, PluginsCamelJsonContext.Default.GraphQlResponseWebhookCreateData, ct).ConfigureAwait(false);
            return data.WebhookCreate.Success ? data.WebhookCreate.Webhook?.Id : null;
        }
        catch (LinearAccessDeniedException) { return null; }
    }

    public async Task<bool> UpdateWebhookAsync(string token, string webhookId, Uri url, string secret, CancellationToken ct)
    {
        try
        {
            var data = await QueryAsync(token, LinearGraphQlQueries.WebhookUpdate, new IdInputVars<WebhookUpdateInput>(webhookId, new WebhookUpdateInput(url.AbsoluteUri, secret)),
                PluginsCamelJsonContext.Default.GraphQlRequestIdInputVarsWebhookUpdateInput, PluginsCamelJsonContext.Default.GraphQlResponseWebhookUpdateData, ct).ConfigureAwait(false);
            return data.WebhookUpdate.Success;
        }
        catch (HttpRequestException) { return false; }
    }

    public async Task DeleteWebhookAsync(string token, string webhookId, CancellationToken ct)
    {
        try { await QueryAsync(token, LinearGraphQlQueries.WebhookDelete, new IdVars(webhookId), PluginsCamelJsonContext.Default.GraphQlRequestIdVars, PluginsCamelJsonContext.Default.GraphQlResponseWebhookDeleteData, ct).ConfigureAwait(false); }
        catch (HttpRequestException error) { WarnDeleteMissingWebhook(_logger, error); }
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

    private Task<TData> QueryAsync<TData>(string token, string query, JsonTypeInfo<GraphQlResponse<TData>> responseTypeInfo, CancellationToken ct)
        => QueryAsync<EmptyVars, TData>(token, query, null, PluginsCamelJsonContext.Default.GraphQlRequestEmptyVars, responseTypeInfo, ct);

    private async Task<TData> QueryAsync<TVariables, TData>(
        string token, string query, TVariables? variables,
        JsonTypeInfo<GraphQlRequest<TVariables>> requestTypeInfo, JsonTypeInfo<GraphQlResponse<TData>> responseTypeInfo, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var payload = JsonSerializer.Serialize(new GraphQlRequest<TVariables>(query, variables), requestTypeInfo);
        using var request = ConnectorHttp.Request(HttpMethod.Post, options.Value.ApiUrl, new StringContent(payload, Encoding.UTF8, "application/json"),
            accept: "application/json", headers: headers => headers.TryAddWithoutValidation("Authorization", AuthorizationOf(token)));
        using var response = await egress.Client(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { throw new LinearAccessDeniedException("Linear refused the credential. Connect Linear again."); }
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var parsed = await JsonSerializer.DeserializeAsync(stream, responseTypeInfo, ct).ConfigureAwait(false) ?? throw new HttpRequestException("Linear returned an empty GraphQL response.");
        if (parsed.Errors is { Length: > 0 } errors)
        {
            if (errors.Any(static e => e.Extensions?.Code is "AUTHENTICATION_ERROR" or "FORBIDDEN")) { throw new LinearAccessDeniedException("Linear refused the credential. Connect Linear again."); }
            throw new HttpRequestException("Linear answered the query with errors.");
        }
        return parsed.Data ?? throw new HttpRequestException("Linear response contained no data.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Deleting a Linear webhook failed because it may already be gone.")]
    private static partial void WarnDeleteMissingWebhook(ILogger logger, Exception exception);
}
