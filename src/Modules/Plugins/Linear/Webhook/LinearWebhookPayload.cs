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
                Assignee: Nested(data, "assignee", "displayName") ?? Nested(data, "assignee", "name"),
                Team: Nested(data, "team", "key"),
                UpdatedAt: Timestamp(data, "updatedAt"),
                Priority: data.TryGetProperty("priority", out var priority) && priority.ValueKind == JsonValueKind.Number ? (int)priority.GetDouble() : 0,
                Blocks: LinearApi.RelationIdentifiers(data, "relations", "relatedIssue") ?? StringList(data, "blocks"),
                BlockedBy: LinearApi.RelationIdentifiers(data, "inverseRelations", "issue") ?? StringList(data, "blockedBy"),
                Description: Text(data, "description"),
                Project: Nested(data, "project", "slugId") ?? Nested(data, "project", "name"),
                Milestone: Nested(data, "projectMilestone", "name"),
                Labels: LabelNames(data),
                CreatedAt: Timestamp(data, "createdAt")),
            "Comment" when Text(data, "id") is { } commentId && (Text(data, "issueId") ?? Nested(data, "issue", "id")) is { } commentIssue => new LinearWebhookEvent(
                delivery, type, action, organization,
                IssueId: commentIssue,
                Identifier: Nested(data, "issue", "identifier"),
                Title: Nested(data, "issue", "title"),
                Url: url,
                Team: Nested(data, "issue", "team", "key"),
                CommentId: commentId,
                CommentAuthor: Nested(data, "user", "displayName") ?? Nested(data, "user", "name"),
                UpdatedAt: Timestamp(data, "updatedAt") ?? Timestamp(data, "createdAt"),
                CommentBody: Text(data, "body"),
                CreatedAt: Timestamp(data, "createdAt")),
            _ => null,
        };
    }

    private static DateTimeOffset? Timestamp(JsonElement value, string name)
        => value.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String && prop.TryGetDateTimeOffset(out var dt) ? dt : null;

    private static string? Text(JsonElement value, string name)
        => value.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String ? found.GetString() : null;

    private static string? Nested(JsonElement value, string parent, string name)
        => value.TryGetProperty(parent, out var found) && found.ValueKind == JsonValueKind.Object ? Text(found, name) : null;

    private static string? Nested(JsonElement value, string parent, string child, string name)
        => value.TryGetProperty(parent, out var found) && found.ValueKind == JsonValueKind.Object ? Nested(found, child, name) : null;

    private static string[]? LabelNames(JsonElement data)
    {
        if (!data.TryGetProperty("labels", out var labels)) { return null; }
        var items = labels.ValueKind == JsonValueKind.Object && labels.TryGetProperty("nodes", out var nodes) ? nodes : labels;
        if (items.ValueKind != JsonValueKind.Array) { return null; }

        List<string>? names = null;
        HashSet<string>? seen = null;
        foreach (var item in items.EnumerateArray())
        {
            var text = item.ValueKind == JsonValueKind.String ? item.GetString() : Text(item, "name");
            if (string.IsNullOrWhiteSpace(text)) { continue; }
            var clean = text.Trim();
            seen ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (seen.Add(clean))
            {
                names ??= [];
                names.Add(clean);
            }
        }

        return names is { Count: > 0 } ? [.. names] : null;
    }

    private static string[]? StringList(JsonElement value, string name)
    {
        if (!value.TryGetProperty(name, out var found) || found.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<string>? items = null;
        HashSet<string>? seen = null;
        foreach (var element in found.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String) { continue; }
            var text = element.GetString();
            if (string.IsNullOrWhiteSpace(text)) { continue; }
            var clean = text.Trim();
            seen ??= new HashSet<string>(StringComparer.Ordinal);
            if (seen.Add(clean))
            {
                items ??= [];
                items.Add(clean);
            }
        }

        return items is { Count: > 0 } ? [.. items] : null;
    }
}
