using System.Globalization;
using System.Text;
using IntoChat.Memory;

namespace IntoChat.Modules.AI.Memory;

[Neuron(IBrainMemory.NeuronType), StatelessNeuron]
internal sealed class BrainMemoryNeuron(
    IMemoryStore? store = null,
    IMemoryEmbedder? embedder = null,
    IMemoryScopeAuthorizer? authorizer = null) : Neuron, IBrainMemory
{
    private readonly IMemoryStore _store = store ?? new IntoChat.Persistence.Memory.InMemoryMemoryStore();
    private readonly IMemoryScopeAuthorizer _authorizer = authorizer ?? new OwnerOnlyMemoryScopeAuthorizer();

    public async Task<BrainMemoryHit[]> SearchMemory(
        string query, string? person = null, string? fromIso = null, string? toIso = null, int limit = 8, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        var bounded = Math.Clamp(limit, 1, 24);
        var embedding = await TryEmbedAsync(query, ct);
        var results = await _store.SearchAsync(new MemorySearchQuery(
            BrainId: Id.Brain.Value,
            Text: query ?? string.Empty,
            AllowedScopes: ResolveAllowedScopes(),
            QueryEmbedding: embedding,
            Person: person,
            FromUtc: ParseIso(fromIso),
            ToUtc: ParseIso(toIso),
            Limit: bounded), ct);

        return [.. results.Select(static r => new BrainMemoryHit(
            r.Item.Id,
            r.Item.Kind.ToString().ToLowerInvariant(),
            r.Item.Title,
            r.Item.Content,
            r.Score,
            r.Item.OccurredAt))];
    }

    public async Task<BrainMemoryDetail?> ReadMemoryDetail(string memoryIdOrRef, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        if (string.IsNullOrWhiteSpace(memoryIdOrRef)) { return null; }
        var item = await _store.GetAsync(Id.Brain.Value, memoryIdOrRef.Trim(), ResolveAllowedScopes(), ct);
        return item is null
            ? null
            : new BrainMemoryDetail(item.Id, item.Kind.ToString().ToLowerInvariant(), item.Title, item.Content, [], []);
    }

    public async Task<string> RememberFactOrRule(
        string subject, string text, string kind = "fact", string scope = "owner", int importance = 7, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var title = subject.Trim();
        var content = text.Trim();
        var normalizedScope = NormalizeScope(scope);
        var embedding = await TryEmbedAsync($"{title}\n{content}", ct);
        var item = new MemoryItem(
            Id: Guid.NewGuid().ToString("N"),
            BrainId: Id.Brain.Value,
            ScopeId: normalizedScope,
            Kind: ParseKind(kind),
            Title: title,
            Content: content,
            InformationCid: null,
            Importance: Math.Clamp(importance, 1, 10),
            OccurredAt: Context.Time.GetUtcNow(),
            Embedding: embedding);

        return await _store.UpsertAsync(item, ct);
    }

    public Task<bool> ForgetMemory(string memoryIdOrItemId, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        return string.IsNullOrWhiteSpace(memoryIdOrItemId)
            ? Task.FromResult(false)
            : _store.DeleteAsync(Id.Brain.Value, memoryIdOrItemId.Trim(), ct);
    }

    public async Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        var noteId = $"note:{(string.IsNullOrWhiteSpace(slice) ? "scratchpad" : slice.Trim().ToLowerInvariant())}";
        if (content is null)
        {
            var existing = await _store.GetAsync(Id.Brain.Value, noteId, ResolveAllowedScopes(), ct);
            return existing?.Content ?? string.Empty;
        }

        var trimmed = content.Trim();
        var embedding = await TryEmbedAsync(trimmed, ct);
        _ = await _store.UpsertAsync(new MemoryItem(
            Id: noteId,
            BrainId: Id.Brain.Value,
            ScopeId: ActiveScopeKey(),
            Kind: MemoryKind.Preference,
            Title: noteId,
            Content: trimmed,
            InformationCid: null,
            Importance: 8,
            OccurredAt: Context.Time.GetUtcNow(),
            Embedding: embedding), ct);
        return trimmed;
    }

    public async Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        if (string.IsNullOrWhiteSpace(nameOrEmail)) { return null; }
        var needle = nameOrEmail.Trim().TrimStart('@');
        var hits = await SearchMemory(needle, person: needle, limit: 8, ct: ct);
        if (hits.Length == 0) { return null; }

        var recent = hits.Select(static h => $"{h.Title}: {h.Snippet}").ToArray();
        return new PersonBriefResult(needle, null, null, hits.Length, recent, []);
    }

    public async Task<BrainMemoryTurnPack> AssembleTurnPack(string query, string? activeScope = "owner", int limit = 8, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        var scopes = ResolveAllowedScopes(activeScope);
        var rules = await _store.ListByKindAsync(Id.Brain.Value, scopes, MemoryKind.Rule, 12, ct);
        var prefs = await _store.ListByKindAsync(Id.Brain.Value, scopes, MemoryKind.Preference, 12, ct);
        var hits = string.IsNullOrWhiteSpace(query) ? [] : await SearchMemory(query, limit: Math.Clamp(limit, 1, 20), ct: ct);

        var standingRules = rules.Select(static r => $"{r.Title}: {r.Content}").ToArray();
        var learnedPrefs = prefs.Select(static p => $"{p.Title}: {p.Content}").ToArray();
        var recalled = hits.Select(static h => $"[{h.Kind}] {h.Title}: {h.Snippet}").ToArray();
        var block = FormatTurnBlock(standingRules, learnedPrefs, recalled);
        return new BrainMemoryTurnPack(standingRules, learnedPrefs, recalled, block);
    }

    public async Task RecordSettledTurn(
        string conversationId, string runId, string agentId, string? userText, string? replyText,
        string? memoryScopeKey = null, string? squadScopeKey = null, CancellationToken ct = default)
    {
        _ = RequireSameBrain();
        var summary = BuildTurnSummary(userText, replyText);
        if (summary.Length == 0) { return; }

        var scope = NormalizeScope(memoryScopeKey ?? squadScopeKey ?? "owner");
        var embedding = await TryEmbedAsync(summary, ct);
        var id = string.IsNullOrWhiteSpace(runId) ? Guid.NewGuid().ToString("N") : $"turn:{conversationId}:{runId}";
        _ = await _store.UpsertAsync(new MemoryItem(
            Id: id,
            BrainId: Id.Brain.Value,
            ScopeId: scope,
            Kind: MemoryKind.Episode,
            Title: string.IsNullOrWhiteSpace(agentId) ? "turn" : agentId.Trim(),
            Content: summary,
            InformationCid: null,
            Importance: 5,
            OccurredAt: Context.Time.GetUtcNow(),
            Embedding: embedding), ct);
    }

    private async Task<float[]?> TryEmbedAsync(string? text, CancellationToken ct)
    {
        if (embedder is null || string.IsNullOrWhiteSpace(text)) { return null; }
        var vec = await embedder.EmbedAsync(text, ct);
        return vec.Length > 0 ? vec : null;
    }

    private string ActiveScopeKey()
        => string.Equals(Id.Key, IBrainMemory.DefaultKey, StringComparison.Ordinal) ? "owner" : NormalizeScope(Id.Key);

    private string[] ResolveAllowedScopes(string? requested = null)
    {
        var active = ActiveScopeKey();
        if (string.Equals(active, "owner", StringComparison.OrdinalIgnoreCase)
            && (requested is null || string.Equals(NormalizeScope(requested), "owner", StringComparison.OrdinalIgnoreCase)))
        {
            return [];
        }

        var primary = NormalizeScope(requested ?? active);
        return string.Equals(primary, "owner", StringComparison.OrdinalIgnoreCase)
            ? ["owner"]
            : ["owner", primary];
    }

    private static string NormalizeScope(string? scope)
        => string.IsNullOrWhiteSpace(scope) ? "owner" : scope.Trim();

    private static MemoryKind ParseKind(string? kind)
        => (kind?.Trim().ToLowerInvariant() ?? "fact") switch
        {
            "rule" => MemoryKind.Rule,
            "preference" => MemoryKind.Preference,
            "decision" => MemoryKind.Decision,
            "commitment" => MemoryKind.Commitment,
            "episode" => MemoryKind.Episode,
            _ => MemoryKind.Fact,
        };

    private static DateTimeOffset? ParseIso(string? iso)
        => !string.IsNullOrWhiteSpace(iso) && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)
            ? dt
            : null;

    private static string BuildTurnSummary(string? userText, string? replyText)
    {
        var u = userText?.Trim() ?? string.Empty;
        var r = replyText?.Trim() ?? string.Empty;
        if (u.Length == 0 && r.Length == 0) { return string.Empty; }
        var combined = u.Length == 0 ? r : r.Length == 0 ? u : $"User: {u}\nAssistant: {r}";
        return combined.Length <= 1_200 ? combined : combined[..1_200];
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
}
