using System.Text.Json;
using IntoChat.OS.Modules.Infrastructure.Contracts.Http;

namespace IntoChat.OS.Modules.Linear.Webhook;

internal static class LinearWebhookPayload
{
    internal static readonly TimeSpan Window = DigitalBrain.Runtime.Http.Webhooks.WebhookScheme.LinearFreshness;

    public static bool Fresh(JsonElement payload, DateTimeOffset now)
        => payload.TryGetProperty("webhookTimestamp", out var stamp) && stamp.ValueKind == JsonValueKind.Number && stamp.TryGetInt64(out var ms)
            && Math.Abs(now.ToUnixTimeMilliseconds() - ms) <= (long)Window.TotalMilliseconds;

    public static string? OrganizationOf(JsonElement payload)
        => payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("organizationId", out var org) && org.ValueKind == JsonValueKind.String ? org.GetString() : null;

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
            "Issue" when Text(data, "id") is { } issueId => ParseIssueEvent(delivery, type, action, organization, url, issueId, data),
            "Comment" when Text(data, "id") is { } commentId && (Text(data, "issueId") ?? Nested(data, "issue", "id")) is { } commentIssue
                => ParseCommentEvent(delivery, type, action, organization, url, commentId, commentIssue, data),
            _ => null,
        };
    }

    private static LinearWebhookEvent ParseIssueEvent(string delivery, string type, string action, string organization, string? url, string issueId, JsonElement data)
        => new(delivery, type, action, organization, IssueId: issueId, Identifier: Text(data, "identifier"), Title: Text(data, "title"),
            Url: url, State: Nested(data, "state", "name"), Assignee: Nested(data, "assignee", "displayName") ?? Nested(data, "assignee", "name"),
            Team: Nested(data, "team", "key"), UpdatedAt: Timestamp(data, "updatedAt"),
            Priority: data.TryGetProperty("priority", out var priority) && priority.ValueKind == JsonValueKind.Number ? (int)priority.GetDouble() : 0,
            Blocks: RelationIdentifiers(data, "relations", "relatedIssue") ?? StringList(data, "blocks"),
            BlockedBy: RelationIdentifiers(data, "inverseRelations", "issue") ?? StringList(data, "blockedBy"),
            Description: Text(data, "description"), Project: Nested(data, "project", "slugId") ?? Nested(data, "project", "name"),
            Milestone: Nested(data, "projectMilestone", "name"), Labels: LabelNames(data), CreatedAt: Timestamp(data, "createdAt"));

    private static LinearWebhookEvent ParseCommentEvent(string delivery, string type, string action, string organization, string? url, string commentId, string commentIssue, JsonElement data)
        => new(delivery, type, action, organization, IssueId: commentIssue, Identifier: Nested(data, "issue", "identifier"),
            Title: Nested(data, "issue", "title"), Url: url, Team: Nested(data, "issue", "team", "key"), CommentId: commentId,
            CommentAuthor: Nested(data, "user", "displayName") ?? Nested(data, "user", "name"),
            UpdatedAt: Timestamp(data, "updatedAt") ?? Timestamp(data, "createdAt"),
            CommentBody: Text(data, "body"), CreatedAt: Timestamp(data, "createdAt"));

    private static DateTimeOffset? Timestamp(JsonElement value, string name) => ConnectorJson.Timestamp(value, name);
    private static string? Text(JsonElement value, string name) => ConnectorJson.OptionalString(value, name);
    private static string? Nested(JsonElement value, string parent, string name) => ConnectorJson.NestedString(value, parent, name);
    private static string? Nested(JsonElement value, string parent, string child, string name)
        => value.TryGetProperty(parent, out var found) && found.ValueKind == JsonValueKind.Object ? Nested(found, child, name) : null;

    private static string[]? RelationIdentifiers(JsonElement node, string field, string targetField)
    {
        if (!node.TryGetProperty(field, out var container)) { return null; }
        var items = container.ValueKind == JsonValueKind.Object && container.TryGetProperty("nodes", out var nodes) ? nodes : container;
        if (items.ValueKind != JsonValueKind.Array) { return null; }
        var result = items.EnumerateArray()
            .Where(static item => item.ValueKind == JsonValueKind.Object && string.Equals(Text(item, "type"), "blocks", StringComparison.OrdinalIgnoreCase))
            .Select(item => Nested(item, targetField, "identifier"))
            .Where(static id => !string.IsNullOrWhiteSpace(id)).Select(static id => id!.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        return result.Length > 0 ? result : null;
    }

    private static string[]? LabelNames(JsonElement data)
    {
        if (!data.TryGetProperty("labels", out var labels)) { return null; }
        var items = labels.ValueKind == JsonValueKind.Object && labels.TryGetProperty("nodes", out var nodes) ? nodes : labels;
        if (items.ValueKind != JsonValueKind.Array) { return null; }
        return DistinctStrings(items.EnumerateArray().Select(static i => i.ValueKind == JsonValueKind.String ? i.GetString() : Text(i, "name")), StringComparer.OrdinalIgnoreCase);
    }

    private static string[]? StringList(JsonElement value, string name)
        => value.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.Array
            ? DistinctStrings(found.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.String).Select(static e => e.GetString()), StringComparer.Ordinal)
            : null;

    private static string[]? DistinctStrings(IEnumerable<string?> values, StringComparer comparer)
    {
        var seen = new HashSet<string>(comparer);
        var list = values.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s!.Trim()).Where(seen.Add).ToArray();
        return list.Length > 0 ? list : null;
    }
}
