using System.Text.Json;

namespace IntoChat.OS.Modules.Linear.Webhook;

// A Linear webhook payload: Linear signs it with Linear-Signature (WebhookScheme.Linear) and stamps it with webhookTimestamp
// (unix milliseconds); a delivery older than a minute is refused.
internal static class LinearWebhookPayload
{
    internal static readonly TimeSpan Window = DigitalBrain.Runtime.Http.Webhooks.WebhookScheme.LinearFreshness;

    public static bool Fresh(JsonElement payload, DateTimeOffset now)
        => payload.TryGetProperty("webhookTimestamp", out var stamp) && stamp.ValueKind == JsonValueKind.Number && stamp.TryGetInt64(out var ms)
            && Math.Abs(now.ToUnixTimeMilliseconds() - ms) <= (long)Window.TotalMilliseconds;

    public static string? OrganizationOf(JsonElement payload)
        => payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("organizationId", out var org) && org.ValueKind == JsonValueKind.String ? org.GetString() : null;

    // The event a payload is, or null for a type the connection does not follow (Issue and Comment are).
    public static LinearWebhookEvent? Parse(string delivery, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || OrganizationOf(payload) is not { Length: > 0 } organization
            || Text(payload, "type") is not { } type || Text(payload, "action") is not { } action
            || !payload.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var url = Text(payload, "url") ?? Text(data, "url");
        return type switch
        {
            "Issue" when Text(data, "id") is { } issueId => new LinearWebhookEvent(
                delivery, type, action, organization,
                IssueId: issueId,
                Identifier: Text(data, "identifier"),
                Title: Text(data, "title"),
                Url: url,
                State: Nested(data, "state", "name"),
                Assignee: Nested(data, "assignee", "name"),
                Team: Nested(data, "team", "key"),
                UpdatedAt: data.TryGetProperty("updatedAt", out var updated) && updated.ValueKind == JsonValueKind.String && updated.TryGetDateTimeOffset(out var at) ? at : null,
                Priority: data.TryGetProperty("priority", out var priority) && priority.ValueKind == JsonValueKind.Number ? (int)priority.GetDouble() : 0),
            "Comment" when Text(data, "id") is { } commentId && (Text(data, "issueId") ?? Nested(data, "issue", "id")) is { } commentIssue => new LinearWebhookEvent(
                delivery, type, action, organization,
                IssueId: commentIssue,
                Identifier: Nested(data, "issue", "identifier"),
                Title: Nested(data, "issue", "title"),
                Url: url,
                CommentId: commentId,
                CommentAuthor: Nested(data, "user", "name")),
            _ => null,
        };
    }

    private static string? Text(JsonElement value, string name)
        => value.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String ? found.GetString() : null;

    private static string? Nested(JsonElement value, string parent, string name)
        => value.TryGetProperty(parent, out var found) && found.ValueKind == JsonValueKind.Object ? Text(found, name) : null;
}
