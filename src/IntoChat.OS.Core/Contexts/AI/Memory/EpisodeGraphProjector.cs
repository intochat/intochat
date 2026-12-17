using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed partial class EpisodeGraphProjector(ILogger logger)
{
    public async Task<(string[] Preferences, string[] GraphFacts)> QueryContextAsync(
        string? query,
        IRelateGraph graph,
        CancellationToken ct)
    {
        var prefs = new List<string>();
        var facts = new List<string>();
        try
        {
            await CollectActivePreferencesAsync(graph, prefs, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(query))
            {
                await CollectQueryFactsAsync(query, graph, facts, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRelateContextQuerySkipped(logger, ex);
        }

        return ([.. prefs], [.. facts.Take(6)]);
    }

    public async Task UpsertTurnMetadataAsync(
        string brainId,
        string memoryId,
        string conversationId,
        string kindTag,
        string title,
        MemoryTurnChunkInput chunk,
        string[] participants,
        IRelateGraph graph,
        CancellationToken ct)
    {
        try
        {
            var epKey = $"{brainId}:{conversationId}";
            await UpsertMemoryAndEpisodeAsync(graph, memoryId, epKey, kindTag, title, conversationId, summaryText: null, chunk.OccurredAt, ct).ConfigureAwait(false);
            await UpsertParticipantsAsync(graph, epKey, participants, ct).ConfigureAwait(false);

            if (chunk.IsOwner)
            {
                await UpsertOwnerPreferencesAsync(graph, brainId, EpisodeTranscriptDistiller.ExtractOwnerPreferences([chunk]), chunk.OccurredAt.ToString("O"), ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogTurnGraphUpsertSkipped(logger, ex);
        }
    }

    public async Task UpsertEpisodeAsync(
        string brainId,
        string memoryId,
        MemoryEpisodeInput episode,
        string kindTag,
        string summaryText,
        string[] participants,
        string[] decisions,
        string[] actions,
        string[] ownerPreferences,
        IRelateGraph graph,
        CancellationToken ct)
    {
        try
        {
            var epKey = $"{brainId}:{episode.EpisodeId}";
            var occurredAt = episode.EndedAt != default ? episode.EndedAt : episode.StartedAt;
            await UpsertMemoryAndEpisodeAsync(graph, memoryId, epKey, kindTag, episode.Title, episode.ConversationId, summaryText, occurredAt, ct).ConfigureAwait(false);
            await UpsertParticipantsAsync(graph, epKey, participants, ct).ConfigureAwait(false);
            await UpsertDecisionsAndActionsAsync(graph, epKey, decisions, actions, ct).ConfigureAwait(false);
            await UpsertOwnerPreferencesAsync(graph, brainId, ownerPreferences, occurredAt.ToString("O"), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEpisodeGraphUpsertSkipped(logger, ex);
        }
    }

    private static async Task CollectActivePreferencesAsync(IRelateGraph graph, List<string> prefs, CancellationToken ct)
    {
        var prefRes = await graph.QueryRead(
            "MATCH (p:Preference) WHERE NOT ()-[:SUPERSEDES]->(p) RETURN p.text AS text ORDER BY coalesce(p.updatedAt, p.recordedAt) DESC LIMIT 8",
            maxRows: 8,
            ct: ct).ConfigureAwait(false);
        if (!prefRes.Succeeded) { return; }

        foreach (var row in prefRes.Rows)
        {
            if (row.TryGetValue("text", out var t) && t?.ToString() is { Length: > 0 } text)
            {
                prefs.Add(text);
            }
        }
    }

    private static async Task CollectQueryFactsAsync(string query, IRelateGraph graph, List<string> facts, CancellationToken ct)
    {
        var tokens = LocalHybridVectorMemoryIndex.TokenizeBilingual(query)
            .Where(static t => t.Length >= 3)
            .OrderByDescending(static t => t.Length)
            .Take(5)
            .ToArray();
        if (tokens.Length == 0) { return; }

        var parameters = new Dictionary<string, object?> { ["tokens"] = tokens };
        var epRes = await graph.QueryRead(
            """
            MATCH (p:Person)-[:PARTICIPATED_IN]->(e:Episode)
            WHERE ANY(tok IN $tokens WHERE toLower(p.name) CONTAINS tok OR toLower(coalesce(p.email, '')) CONTAINS tok OR toLower(e.title) CONTAINS tok)
            OPTIONAL MATCH (e)-[:PRODUCED_DECISION]->(d:Decision)
            OPTIONAL MATCH (e)-[:PRODUCED_ACTION]->(a:ActionItem)
            RETURN p.name AS person, e.title AS title, e.occurredAt AS at, e.summary AS summary,
                   collect(DISTINCT d.text) AS decisions, collect(DISTINCT a.text) AS actions
            ORDER BY e.occurredAt DESC
            LIMIT 6
            """,
            parameters,
            maxRows: 6,
            ct: ct).ConfigureAwait(false);
        if (epRes.Succeeded)
        {
            foreach (var row in epRes.Rows)
            {
                var title = row.GetValueOrDefault("title")?.ToString();
                var summary = row.GetValueOrDefault("summary")?.ToString();
                if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(summary))
                {
                    AddUniqueFact(facts, $"{title}: {summary}".Trim(' ', ':'));
                }
            }
        }

        var mtgRes = await graph.QueryRead(
            """
            MATCH (m:Meeting)
            WHERE ANY(tok IN $tokens WHERE toLower(m.title) CONTAINS tok)
               OR EXISTS { MATCH (p:Person)-[:ATTENDED]->(m) WHERE ANY(tok IN $tokens WHERE toLower(p.name) CONTAINS tok OR toLower(coalesce(p.email, '')) CONTAINS tok) }
            OPTIONAL MATCH (rec:Recording)-[:RECORDING_OF]->(m)
            OPTIONAL MATCH (rec)-[:PRODUCED_ACTION]->(act:ActionItem)
            RETURN m.title AS title, coalesce(rec.summary, '') AS summary, collect(DISTINCT act.text) AS actions
            ORDER BY m.startAtMs DESC
            LIMIT 5
            """,
            parameters,
            maxRows: 5,
            ct: ct).ConfigureAwait(false);
        if (mtgRes.Succeeded)
        {
            foreach (var row in mtgRes.Rows)
            {
                var title = row.GetValueOrDefault("title")?.ToString();
                var summary = row.GetValueOrDefault("summary")?.ToString();
                if (!string.IsNullOrWhiteSpace(title))
                {
                    var clipped = !string.IsNullOrWhiteSpace(summary) && summary.Length > 200 ? summary[..200] + "…" : summary;
                    AddUniqueFact(facts, string.IsNullOrWhiteSpace(clipped) ? title! : $"{title}: {clipped}");
                }
            }
        }
    }

    private static void AddUniqueFact(List<string> facts, string line)
    {
        if (!facts.Contains(line, StringComparer.Ordinal))
        {
            facts.Add(line);
        }
    }

    private static async Task UpsertMemoryAndEpisodeAsync(
        IRelateGraph graph,
        string memoryId,
        string epKey,
        string kindTag,
        string title,
        string conversationId,
        string? summaryText,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        var occurredIso = occurredAt.ToString("O");
        await graph.UpsertNodeAsync("Memory", "memoryId", memoryId, new Dictionary<string, object?>
        {
            ["memoryId"] = memoryId,
            ["kind"] = kindTag,
            ["title"] = title,
            ["occurredAt"] = occurredIso,
            ["occurredAtMs"] = occurredAt.ToUnixTimeMilliseconds(),
        }, ct).ConfigureAwait(false);

        var episodeProps = new Dictionary<string, object?>
        {
            ["memoryId"] = memoryId,
            ["title"] = title,
            ["kind"] = kindTag,
            ["conversationId"] = conversationId,
            ["occurredAt"] = occurredIso,
        };
        if (summaryText is not null)
        {
            episodeProps["summary"] = summaryText;
        }

        await graph.UpsertNodeAsync("Episode", "id", epKey, episodeProps, ct).ConfigureAwait(false);
        await graph.UpsertRelationshipAsync("Memory", "memoryId", memoryId, "MEMORY_OF", "Episode", "id", epKey, ct: ct).ConfigureAwait(false);
    }

    private static async Task UpsertParticipantsAsync(IRelateGraph graph, string epKey, string[] participants, CancellationToken ct)
    {
        foreach (var person in participants)
        {
            if (MemoryArchiveProjections.TryParseParticipant(person) is { } parsed)
            {
                await graph.UpsertNodeAsync("Person", "key", parsed.Key, new Dictionary<string, object?>
                {
                    ["name"] = parsed.Name,
                    ["email"] = parsed.Email,
                }, ct).ConfigureAwait(false);
                await graph.UpsertRelationshipAsync("Person", "key", parsed.Key, "PARTICIPATED_IN", "Episode", "id", epKey, ct: ct).ConfigureAwait(false);
            }
            else
            {
                await graph.UpsertNodeAsync("Person", "key", person, new Dictionary<string, object?> { ["name"] = person }, ct).ConfigureAwait(false);
                await graph.UpsertRelationshipAsync("Person", "key", person, "PARTICIPATED_IN", "Episode", "id", epKey, ct: ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task UpsertDecisionsAndActionsAsync(
        IRelateGraph graph,
        string epKey,
        string[] decisions,
        string[] actions,
        CancellationToken ct)
    {
        foreach (var dec in decisions)
        {
            var decId = EpisodeTranscriptDistiller.DeterministicId("dec", epKey, dec);
            await graph.UpsertNodeAsync("Decision", "id", decId, new Dictionary<string, object?> { ["text"] = dec }, ct).ConfigureAwait(false);
            await graph.UpsertRelationshipAsync("Episode", "id", epKey, "PRODUCED_DECISION", "Decision", "id", decId, ct: ct).ConfigureAwait(false);
        }

        foreach (var act in actions)
        {
            var actId = EpisodeTranscriptDistiller.DeterministicId("act", epKey, act);
            await graph.UpsertNodeAsync("ActionItem", "id", actId, new Dictionary<string, object?>
            {
                ["text"] = act,
                ["status"] = "open",
            }, ct).ConfigureAwait(false);
            await graph.UpsertRelationshipAsync("Episode", "id", epKey, "PRODUCED_ACTION", "ActionItem", "id", actId, ct: ct).ConfigureAwait(false);
        }
    }

    private static async Task UpsertOwnerPreferencesAsync(
        IRelateGraph graph,
        string brainId,
        string[] ownerPreferences,
        string updatedAtIso,
        CancellationToken ct)
    {
        foreach (var pref in ownerPreferences)
        {
            var prefId = EpisodeTranscriptDistiller.DeterministicId("pref", brainId, pref.ToLowerInvariant());
            await graph.UpsertNodeAsync("Preference", "id", prefId, new Dictionary<string, object?>
            {
                ["text"] = pref,
                ["updatedAt"] = updatedAtIso,
            }, ct).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "EpisodeMemoryPipeline RelateDB context query skipped")]
    private static partial void LogRelateContextQuerySkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "EpisodeMemoryPipeline turn graph upsert skipped")]
    private static partial void LogTurnGraphUpsertSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "EpisodeMemoryPipeline episode graph upsert skipped")]
    private static partial void LogEpisodeGraphUpsertSkipped(ILogger logger, Exception error);
}
