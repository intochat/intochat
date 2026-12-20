using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

public static partial class EpistemicClaimGraph
{
    public static async Task<EpistemicContextSnapshot> QueryActiveContextAsync(
        IRelateGraph graph,
        string scopeKey,
        long? asOfUnixMs = null,
        int maxItems = 12,
        CancellationToken ct = default)
    {
        var cutoff = asOfUnixMs ?? long.MaxValue;
        var parameters = new Dictionary<string, object?> { ["scopeKey"] = scopeKey, ["asOf"] = cutoff };
        var activeClaims = await QueryActiveClaimsAsync(graph, parameters, maxItems, ct).ConfigureAwait(false);
        var contradicted = await QueryContradictedClaimsAsync(graph, parameters, maxItems, ct).ConfigureAwait(false);
        var openQuestions = await QueryOpenQuestionsAsync(graph, parameters, maxItems, ct).ConfigureAwait(false);
        return new EpistemicContextSnapshot(activeClaims, contradicted, openQuestions);
    }

    private static async Task<EpistemicClaim[]> QueryActiveClaimsAsync(
        IRelateGraph graph, Dictionary<string, object?> parameters, int maxItems, CancellationToken ct)
    {
        var res = await graph.QueryRead(
            """
            MATCH (c:Claim)
            WHERE c.scopeKey = $scopeKey AND c.recordedAtMs <= $asOf
              AND NOT EXISTS { MATCH (newer:Claim)-[:REPLACES]->(c) WHERE newer.recordedAtMs <= $asOf }
            RETURN c.id AS id, c.scopeKey AS scopeKey, c.topic AS topic, c.statement AS statement,
                   c.authorId AS authorId, c.episodeId AS episodeId, c.recordedAtMs AS recordedAtMs, c.confidence AS confidence
            ORDER BY c.recordedAtMs DESC
            """, parameters, maxRows: maxItems, ct: ct).ConfigureAwait(false);
        return res.Succeeded ? [.. res.Rows.Select(MapClaim).OfType<EpistemicClaim>()] : [];
    }

    private static async Task<EpistemicClaim[]> QueryContradictedClaimsAsync(
        IRelateGraph graph, Dictionary<string, object?> parameters, int maxItems, CancellationToken ct)
    {
        var res = await graph.QueryRead(
            """
            MATCH (c:Claim)-[:CONTRADICTS]-(other:Claim)
            WHERE c.scopeKey = $scopeKey AND c.recordedAtMs <= $asOf AND other.recordedAtMs <= $asOf
              AND NOT EXISTS { MATCH (n1:Claim)-[:REPLACES]->(c) WHERE n1.recordedAtMs <= $asOf }
              AND NOT EXISTS { MATCH (n2:Claim)-[:REPLACES]->(other) WHERE n2.recordedAtMs <= $asOf }
            RETURN DISTINCT c.id AS id, c.scopeKey AS scopeKey, c.topic AS topic, c.statement AS statement,
                   c.authorId AS authorId, c.episodeId AS episodeId, c.recordedAtMs AS recordedAtMs, c.confidence AS confidence
            ORDER BY c.recordedAtMs DESC
            """, parameters, maxRows: maxItems, ct: ct).ConfigureAwait(false);
        return res.Succeeded ? [.. res.Rows.Select(MapClaim).OfType<EpistemicClaim>()] : [];
    }

    private static async Task<EpistemicQuestion[]> QueryOpenQuestionsAsync(
        IRelateGraph graph, Dictionary<string, object?> parameters, int maxItems, CancellationToken ct)
    {
        var res = await graph.QueryRead(
            """
            MATCH (q:Question)
            WHERE q.scopeKey = $scopeKey AND q.recordedAtMs <= $asOf
              AND NOT EXISTS {
                  MATCH (ans:Claim)-[:ANSWERS]->(q)
                  WHERE ans.recordedAtMs <= $asOf
                    AND NOT EXISTS { MATCH (newer:Claim)-[:REPLACES]->(ans) WHERE newer.recordedAtMs <= $asOf }
              }
            RETURN q.id AS id, q.scopeKey AS scopeKey, q.topic AS topic, q.prompt AS prompt,
                   q.authorId AS authorId, q.episodeId AS episodeId, q.recordedAtMs AS recordedAtMs
            ORDER BY q.recordedAtMs DESC
            """, parameters, maxRows: maxItems, ct: ct).ConfigureAwait(false);
        return res.Succeeded ? [.. res.Rows.Select(MapQuestion).OfType<EpistemicQuestion>()] : [];
    }

    private static EpistemicClaim? MapClaim(IReadOnlyDictionary<string, object?> row)
    {
        var id = row.GetValueOrDefault("id")?.ToString();
        var statement = row.GetValueOrDefault("statement")?.ToString();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(statement)) { return null; }
        return new EpistemicClaim(
            id,
            row.GetValueOrDefault("scopeKey")?.ToString() ?? string.Empty,
            row.GetValueOrDefault("topic")?.ToString() ?? string.Empty,
            statement,
            row.GetValueOrDefault("authorId")?.ToString() ?? string.Empty,
            row.GetValueOrDefault("episodeId")?.ToString() ?? string.Empty,
            ReadLong(row.GetValueOrDefault("recordedAtMs")),
            ReadDouble(row.GetValueOrDefault("confidence"), 1.0));
    }

    private static EpistemicQuestion? MapQuestion(IReadOnlyDictionary<string, object?> row)
    {
        var id = row.GetValueOrDefault("id")?.ToString();
        var prompt = row.GetValueOrDefault("prompt")?.ToString();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(prompt)) { return null; }
        return new EpistemicQuestion(
            id,
            row.GetValueOrDefault("scopeKey")?.ToString() ?? string.Empty,
            row.GetValueOrDefault("topic")?.ToString() ?? string.Empty,
            prompt,
            row.GetValueOrDefault("authorId")?.ToString() ?? string.Empty,
            row.GetValueOrDefault("episodeId")?.ToString() ?? string.Empty,
            ReadLong(row.GetValueOrDefault("recordedAtMs")));
    }

    private static long ReadLong(object? value) => value switch
    {
        long l => l,
        int i => i,
        double d => (long)d,
        string s when long.TryParse(s, out var p) => p,
        _ => 0L,
    };

    private static double ReadDouble(object? value, double fallback) => value switch
    {
        double d => d,
        float f => f,
        long l => l,
        int i => i,
        _ => fallback,
    };
}
