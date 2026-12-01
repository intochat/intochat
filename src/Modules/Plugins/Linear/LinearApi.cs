using System.Globalization;
using DigitalBrain.Capabilities.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Host.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Linear;

internal sealed record LinearIdentity(string OrganizationId, string OrganizationName, string UrlKey, string ViewerName);

internal sealed record LinearComment(string Id, string IssueId, string Identifier, string Author, string Url, DateTimeOffset CreatedAt);

internal sealed class LinearAccessDeniedException(string message) : Exception(message);

// Linear's GraphQL API. A personal API key (lin_api_) goes in the Authorization header as is; an OAuth access token as Bearer.
internal interface ILinearApi
{
    Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct);

    Task<LinearIssueSnapshot[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct);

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
}

internal readonly record struct LinearRevokeResult(LinearRevocation Outcome, bool RefreshRevoked);

// NoClient: no client id is configured to revoke with. NotGrantOwner: the cloud will never revoke this brokered grant.
internal enum LinearRevocation { Revoked, Failed, NoClient, NotGrantOwner }

internal sealed class LinearApi(IEgress egress, IOptions<LinearOptions> options) : ILinearApi
{
    // The one host the Linear client may reach (EgressPolicy.FixedHosts).
    public const string Host = "api.linear.app";

    public const string HttpClientName = "IntoChat.OS.Linear";
    internal const int Page = 50;

    private const string IdentityQuery = "query { viewer { id name displayName } organization { id name urlKey } }";

    private const string IssuesQuery = """
        query($since: DateTimeOrDuration!) {
          issues(first: 50, orderBy: updatedAt, filter: { updatedAt: { gt: $since } }) {
            nodes {
              id identifier title url priority createdAt updatedAt
              state { name }
              assignee { name }
              team { key }
              relations { nodes { type relatedIssue { identifier } } }
              inverseRelations { nodes { type issue { identifier } } }
            }
          }
        }
        """;

    private const string CommentsQuery = """
        query($since: DateTimeOrDuration!) {
          comments(first: 50, orderBy: createdAt, filter: { createdAt: { gt: $since } }) {
            nodes { id url createdAt user { name } issue { id identifier } }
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

    public async Task<LinearIssueSnapshot[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
    {
        using var document = await QueryAsync(token, IssuesQuery, Since(since), ct).ConfigureAwait(false);
        return [.. document.RootElement.GetProperty("data").GetProperty("issues").GetProperty("nodes").EnumerateArray().Select(Issue)];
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
                node.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object ? Text(user, "name") ?? "" : "",
                Text(node, "url") ?? "",
                node.GetProperty("createdAt").GetDateTimeOffset()))];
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
            DigitalBrain.Log.Swallow.LogSwallowed(OsConsoleLog.For<LinearApi>(), error, "deleting a Linear webhook that is already gone");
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

    // RFC 7009: the token in the "token" form field with its hint, sent as the OAuth client (client_id, and client_secret where this
    // kernel holds it), never with a token as the bearer. Revoked only on 200, or on an answer for a token Linear no longer holds:
    // 401 or 400 {"error":"Token not found"} (what Linear answered an unknown or revoked token, probed 1 Dec 2026, whatever the client
    // id), or a 400 invalid_grant / invalid_token (RFC 6749/7009, as cloud#88 accepts too). Any other refusal (invalid_client,
    // invalid_request, unsupported_token_type, an unreadable body) leaves the token live: Failed, kept, retried.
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

    // Whether a refused revocation says Linear no longer holds the token at all, which is the only refusal that leaves nothing live.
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
            // Exactly {"error":"Token not found"} (whitespace aside), as cloud#88 requires: no other property, case-sensitive.
            TokenNotFound => properties == 1 && status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized,
            "invalid_grant" or "invalid_token" => status == HttpStatusCode.BadRequest,
            _ => false,
        };
    }

    internal static LinearIssueSnapshot Issue(JsonElement node) => new(
        node.GetProperty("id").GetString()!,
        Text(node, "identifier") ?? "",
        Text(node, "title") ?? "",
        Text(node, "url") ?? "",
        Nested(node, "state", "name") ?? "",
        Nested(node, "assignee", "name"),
        Nested(node, "team", "key"),
        node.TryGetProperty("updatedAt", out var updated) && updated.ValueKind == JsonValueKind.String ? updated.GetDateTimeOffset() : DateTimeOffset.MinValue,
        node.TryGetProperty("priority", out var priority) && priority.ValueKind == JsonValueKind.Number ? (int)priority.GetDouble() : 0,
        node.TryGetProperty("createdAt", out var created) && created.ValueKind == JsonValueKind.String ? created.GetDateTimeOffset() : null,
        RelationIdentifiers(node, "relations", "relatedIssue"),
        RelationIdentifiers(node, "inverseRelations", "issue"));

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

    private static string? Text(JsonElement value, string name)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String ? found.GetString() : null;

    private static string? Nested(JsonElement value, string parent, string name)
        => value.TryGetProperty(parent, out var found) && found.ValueKind == JsonValueKind.Object ? Text(found, name) : null;
}
