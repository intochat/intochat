using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Entities;

namespace IntoChat.OS.Modules.AI.Decisions;

internal static class DocumentationIndexLookup
{
    private const string ResourceName = "IntoChat.OS.Modules.AI.Decisions.BuiltInDocsIndex.json";
    private static readonly Lazy<DocumentationSearchHit[]> BuiltInDocsIndex = new(LoadBuiltInDocs);

    public static DocumentationPageSnapshot LookupOfflinePage(string cleanUrl)
    {
        var cached = BuiltInDocsIndex.Value.FirstOrDefault(h => string.Equals(h.Url, cleanUrl, StringComparison.OrdinalIgnoreCase));
        return cached is not null
            ? new DocumentationPageSnapshot(cached.Url, cached.Title, cached.Snippet, "offline-docs-cache")
            : new DocumentationPageSnapshot(cleanUrl, cleanUrl, string.Empty, "offline-docs-cache");
    }

    public static DocumentationSearchHit[] SearchOfflineCache(string query, int limit)
    {
        var tokens = query.Split([' ', '\t', ',', '.', '/', '-', '_'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var items = BuiltInDocsIndex.Value;
        var scored = items
            .Select(doc =>
            {
                var hay = $"{doc.Title} {doc.Snippet} {doc.Url}";
                var matches = tokens.Count(t => t.Length >= 2 && hay.Contains(t, StringComparison.OrdinalIgnoreCase));
                return (Doc: doc, Score: matches);
            })
            .OrderByDescending(static x => x.Score)
            .ToArray();

        var hits = scored.Where(static x => x.Score > 0).Take(limit).Select(static x => x.Doc).ToArray();
        return hits.Length > 0 ? hits : [.. items.Take(Math.Min(limit, items.Length))];
    }

    public static bool TryExtractMcpText(JsonElement root, out string text)
    {
        text = string.Empty;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("isError", out var errProp) && errProp.ValueKind == JsonValueKind.True)
        {
            return false;
        }

        if (root.ValueKind == JsonValueKind.String)
        {
            text = root.GetString() ?? string.Empty;
            return !string.IsNullOrWhiteSpace(text);
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            return TryJoinContentText(content, out text);
        }

        text = root.GetRawText();
        return !string.IsNullOrWhiteSpace(text) && !string.Equals(text, "null", StringComparison.Ordinal);
    }

    public static DocumentationSearchHit[] ParseMcpSearchHits(string rawText, string serverName, int limit)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawText);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("results", out var resultsProp)) { root = resultsProp; }
            if (root.ValueKind != JsonValueKind.Array) { return []; }
            return [.. ExtractHitsFromArray(root, serverName, limit)];
        }
        catch (JsonException) { return []; }
    }

    private static bool TryJoinContentText(JsonElement content, out string text)
    {
        var sb = new StringBuilder();
        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            {
                if (sb.Length > 0) { sb.Append('\n'); }
                sb.Append(textProp.GetString());
            }
        }

        text = sb.ToString();
        return sb.Length > 0;
    }

    private static List<DocumentationSearchHit> ExtractHitsFromArray(JsonElement root, string serverName, int limit)
    {
        var hits = new List<DocumentationSearchHit>(limit);
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { continue; }
            var title = item.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "";
            var url = item.TryGetProperty("url", out var up) ? up.GetString() ?? "" : "";
            var snippet = item.TryGetProperty("content", out var cp) ? cp.GetString() ?? "" :
                          item.TryGetProperty("snippet", out var sp) ? sp.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(snippet)) { continue; }
            hits.Add(new DocumentationSearchHit(title, url, snippet, $"mcp:{serverName}"));
            if (hits.Count >= limit) { break; }
        }

        return hits;
    }

    private static DocumentationSearchHit[] LoadBuiltInDocs()
    {
        using var stream = typeof(DocumentationIndexLookup).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{ResourceName}'.");
        return JsonSerializer.Deserialize(stream, AiModuleWebJsonContext.Default.DocumentationSearchHitArray) ?? [];
    }
}
