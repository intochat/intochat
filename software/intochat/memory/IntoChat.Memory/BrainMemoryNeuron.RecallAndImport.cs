using System.Globalization;
using System.Text;
using System.Text.Json;
using IntoChat.Capabilities.Mesh;
using IntoChat.Modules.AI.Memory;

namespace IntoChat.Memory;

public sealed partial class BrainMemoryNeuron
{
    public async Task<BrainMemoryHit[]> ExpandMemoryNeighbors(string memoryId, int limit = 6, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(memoryId)) { return []; }
        var access = await AuthorizeReadAsync(requestedScope: null, ct);
        var seed = await _store.GetAsync(Id.Brain.Value, memoryId.Trim(), access.AllowedScopes, ct);
        if (seed is null) { return []; }

        var bounded = Math.Clamp(limit <= 0 ? 6 : limit, 1, 24);
        if (_store is HybridVectorMemoryStore hybrid)
        {
            var graphNeighbors = hybrid.GraphStore.TraverseNeighbors(Id.Brain.Value, [seed.Id], maxHops: 2, limit: bounded * 2);
            var hits = new List<BrainMemoryHit>(bounded);
            foreach (var neighbor in graphNeighbors)
            {
                var item = await _store.GetAsync(Id.Brain.Value, neighbor.MemoryId, access.AllowedScopes, ct);
                if (item is null) { continue; }
                hits.Add(ToHit(new MemorySearchResult(item, neighbor.Weight)));
                if (hits.Count >= bounded) { break; }
            }

            if (hits.Count > 0)
            {
                return hits.ToArray();
            }
        }

        var queryVec = seed.Embedding ?? await TryEmbedAsync($"{seed.Title}\n{seed.Content}", ct);
        var results = await _store.SearchAsync(new MemorySearchQuery(
            BrainId: Id.Brain.Value,
            Text: $"{seed.Title} {seed.Content}",
            AllowedScopes: access.AllowedScopes,
            QueryEmbedding: queryVec,
            Limit: bounded + 1), ct);

        return [.. results
            .Where(r => !string.Equals(r.Item.Id, seed.Id, StringComparison.Ordinal))
            .Take(bounded)
            .Select(ToHit)];
    }

    public async Task<string?> ReadMemoryTranscript(string memoryId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(memoryId)) { return null; }
        var access = await AuthorizeReadAsync(requestedScope: null, ct);
        var item = await _store.GetAsync(Id.Brain.Value, memoryId.Trim(), access.AllowedScopes, ct);
        if (item is null) { return null; }

        if (casStore is not null && ShardCid.TryParse(item.InformationCid, out var cid))
        {
            var bytes = await casStore.ReadAllAsync(cid, ct);
            if (bytes is { Length: > 0 })
            {
                return Encoding.UTF8.GetString(bytes);
            }
        }

        return item.Content;
    }

    public async Task<bool> UpdateMemory(
        string memoryId, string subject, string text, string? kind = null, int? importance = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(memoryId) || string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var access = await AuthorizeReadAsync(requestedScope: null, ct);
        var existing = await _store.GetAsync(Id.Brain.Value, memoryId.Trim(), access.AllowedScopes, ct);
        if (existing is null || !await _authorizer.CanWriteAsync(Id.Brain.Value, existing.ScopeId, principalId: null, ct))
        {
            return false;
        }

        var title = subject.Trim();
        var content = text.Trim();
        var embedding = await TryEmbedAsync($"{title}\n{content}", ct);
        var updated = existing with
        {
            Title = title,
            Content = content,
            Kind = string.IsNullOrWhiteSpace(kind) ? existing.Kind : ParseKind(kind),
            Importance = importance.HasValue ? Math.Clamp(importance.Value, 1, 10) : existing.Importance,
            OccurredAt = _clock.GetUtcNow(),
            Embedding = embedding,
        };

        _ = await _store.UpsertAsync(updated, ct);
        return true;
    }

    public async Task<int> ImportMemoryArchive(string format, string payload, string scope = "owner", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(format) || string.IsNullOrWhiteSpace(payload)) { return 0; }
        var normalizedScope = NormalizeScope(scope);
        if (!await _authorizer.CanWriteAsync(Id.Brain.Value, normalizedScope, principalId: null, ct))
        {
            throw new UnauthorizedAccessException($"Write to memory scope '{normalizedScope}' was denied.");
        }

        var entries = format.Trim().ToLowerInvariant() switch
        {
            "ics" => ParseIcsArchive(payload),
            "plaud" => ParsePlaudArchive(payload),
            "json" => ParseJsonArchive(payload),
            _ => throw new ArgumentException($"Unsupported archive format '{format}'.", nameof(format)),
        };

        var imported = 0;
        foreach (var (title, content, kind) in entries)
        {
            var cid = await TryPutTranscriptAsync(content, ct);
            var embedding = await TryEmbedAsync($"{title}\n{content}", ct);
            _ = await _store.UpsertAsync(new MemoryItem(
                Guid.NewGuid().ToString("N"), Id.Brain.Value, normalizedScope, kind, title, content, cid, 6, _clock.GetUtcNow(), embedding), ct);
            imported++;
        }

        return imported;
    }

    private async Task<string?> TryPutTranscriptAsync(string text, CancellationToken ct)
    {
        if (casStore is null || string.IsNullOrWhiteSpace(text)) { return null; }
        var put = await casStore.PutAsync(Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8", ct);
        return put.Manifest.RootCid.Value;
    }

    private ValueTask<MemoryScopeAccess> AuthorizeReadAsync(string? requestedScope, CancellationToken ct)
    {
        var effectiveScope = string.IsNullOrWhiteSpace(requestedScope) ? ActiveScopeKey() : NormalizeScope(requestedScope);
        return _authorizer.AuthorizeReadAsync(Id.Brain.Value, effectiveScope, principalId: null, ct);
    }

    private async Task<float[]?> TryEmbedAsync(string? text, CancellationToken ct)
    {
        if (embedder is null || string.IsNullOrWhiteSpace(text)) { return null; }
        var vec = await embedder.EmbedAsync(text, ct);
        return vec.Length > 0 ? vec : null;
    }

    private string ActiveScopeKey()
        => string.Equals(Id.Key, IBrainMemory.DefaultKey, StringComparison.Ordinal) ? "owner" : NormalizeScope(Id.Key);

    private static string NormalizeScope(string? scope) => string.IsNullOrWhiteSpace(scope) ? "owner" : scope.Trim();

    private static BrainMemoryHit ToHit(MemorySearchResult r)
        => new(r.Item.Id, r.Item.Kind.ToString().ToLowerInvariant(), r.Item.Title, r.Item.Content, r.Score, r.Item.OccurredAt);

    private static MemoryKind ParseKind(string? kind)
        => (kind?.Trim().ToLowerInvariant() ?? "fact") switch
        {
            "rule" => MemoryKind.Rule,
            "preference" => MemoryKind.Preference,
            "decision" => MemoryKind.Decision,
            "commitment" => MemoryKind.Commitment,
            "episode" => MemoryKind.Episode,
            "state" => MemoryKind.State,
            "howto" or "how_to" or "how-to" => MemoryKind.HowTo,
            "idea" => MemoryKind.Idea,
            "question" => MemoryKind.Question,
            _ => MemoryKind.Fact,
        };

    private static DateTimeOffset? ParseIso(string? iso)
        => !string.IsNullOrWhiteSpace(iso) && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)
            ? dt
            : null;

    private static string BuildTurnTranscript(string? userText, string? replyText)
    {
        var u = userText?.Trim() ?? string.Empty;
        var r = replyText?.Trim() ?? string.Empty;
        return u.Length == 0 ? r : r.Length == 0 ? u : $"User: {u}\nAssistant: {r}";
    }

    private static string FormatTurnBlock(string[] rules, string[] prefs, string[] recalled)
    {
        if (rules.Length == 0 && prefs.Length == 0 && recalled.Length == 0) { return string.Empty; }
        var sb = new StringBuilder();
        AppendSection(sb, "Standing Rules", rules);
        AppendSection(sb, "Preferences", prefs);
        AppendSection(sb, "Recalled Memory", recalled);
        return sb.ToString().TrimEnd();
    }

    private static void AppendSection(StringBuilder sb, string heading, string[] lines)
    {
        if (lines.Length == 0) { return; }
        _ = sb.AppendLine($"### {heading}");
        foreach (var line in lines) { _ = sb.Append("- ").AppendLine(line); }
        _ = sb.AppendLine();
    }

    private static List<(string Title, string Content, MemoryKind Kind)> ParseIcsArchive(string payload)
    {
        var list = new List<(string, string, MemoryKind)>();
        string? summary = null;
        string? desc = null;
        foreach (var rawLine in payload.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase)) { summary = null; desc = null; }
            else if (line.StartsWith("SUMMARY:", StringComparison.OrdinalIgnoreCase)) { summary = line[8..].Trim(); }
            else if (line.StartsWith("DESCRIPTION:", StringComparison.OrdinalIgnoreCase)) { desc = line[12..].Trim(); }
            else if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(summary))
            {
                list.Add((summary, string.IsNullOrWhiteSpace(desc) ? summary : desc, MemoryKind.Episode));
            }
        }

        return list;
    }

    private static List<(string Title, string Content, MemoryKind Kind)> ParsePlaudArchive(string payload)
    {
        var trimmed = payload.Trim();
        if (trimmed.Length == 0) { return []; }
        var firstLine = trimmed.Split('\n', 2)[0].Trim().TrimStart('#', ' ');
        var title = string.IsNullOrWhiteSpace(firstLine) ? "Plaud Recording" : firstLine;
        return [(title, trimmed, MemoryKind.Episode)];
    }

    private static List<(string Title, string Content, MemoryKind Kind)> ParseJsonArchive(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        var list = new List<(string, string, MemoryKind)>();
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray() : default;
        if (doc.RootElement.ValueKind != JsonValueKind.Array) { return list; }
        foreach (var el in items)
        {
            var title = el.TryGetProperty("title", out var t) ? t.GetString() : null;
            var content = el.TryGetProperty("content", out var c) ? c.GetString() : null;
            var kind = el.TryGetProperty("kind", out var k) ? ParseKind(k.GetString()) : MemoryKind.Fact;
            if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(content))
            {
                list.Add((title.Trim(), content.Trim(), kind));
            }
        }

        return list;
    }
}
