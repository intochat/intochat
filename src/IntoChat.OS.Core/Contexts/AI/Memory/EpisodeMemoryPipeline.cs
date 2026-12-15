using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Unified Day-0 personal memory ingestion &amp; time-aware recall pipeline writing every conversation
/// (1:1 assistant chat, friend DMs/rooms, 1:1 &amp; multi-party LiveKit calls) into the owning user's
/// tenant-isolated Qdrant (<c>brain_episodic_summaries</c> + <c>brain_transcript_chunks</c>) and
/// RelateDB Cypher 25 graph (<c>:Person</c>, <c>:Episode</c>, <c>:Decision</c>, <c>:ActionItem</c>, <c>:Preference</c>).
/// Enforces strict trust boundaries so non-owner participant speech is recorded as attributed episodic
/// facts and NEVER mutates <see cref="MemoryTrustLevel.OwnerDirect"/> preferences.
/// </summary>
internal sealed partial class EpisodeMemoryPipeline(
    IVectorMemoryIndex vectorIndex,
    ILogger<EpisodeMemoryPipeline>? logger = null)
{
    private const int MaxChunkChars = 1_800;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<EpisodeMemoryPipeline>.Instance;

    public async Task RecordInstantTurnChunkAsync(
        string brainId,
        string conversationId,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[]? participants = null,
        IRelateGraph? graph = null,
        string? memoryId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(chunk);
        if (string.IsNullOrWhiteSpace(chunk.Text)) { return; }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.ingest.turn_chunk");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.kind", kind.ToString());

        var kindTag = ToKindTag(kind);
        var trustTag = ToTrustTag(trust);
        var speaker = string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();
        var formatted = $"[{chunk.OccurredAt:HH:mm} {speaker}]: {chunk.Text.Trim()}";
        var effectiveParticipants = NormalizeParticipants(participants, speaker);
        var resolvedMemoryId = string.IsNullOrWhiteSpace(memoryId)
            ? IMemoryEntry.NormalizeKey($"conv:{conversationId}")
            : IMemoryEntry.NormalizeKey(memoryId);

        var chunkDoc = new VectorMemoryDocument(
            Id: DeterministicId("chunk", brainId, conversationId, chunk.ChunkId),
            Kind: kindTag,
            Title: string.IsNullOrWhiteSpace(title) ? $"{kindTag} ({chunk.OccurredAt:yyyy-MM-dd})" : title.Trim(),
            Text: formatted,
            OccurredAt: chunk.OccurredAt,
            Participants: effectiveParticipants,
            ConversationId: conversationId,
            Speaker: speaker,
            Trust: trustTag,
            MemoryId: resolvedMemoryId);

        await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.TranscriptChunksCollection, chunkDoc, ct).ConfigureAwait(false);

        if (graph is not null)
        {
            await UpsertGraphTurnMetadataAsync(brainId, resolvedMemoryId, conversationId, kindTag, chunkDoc.Title, chunk, effectiveParticipants, graph, ct).ConfigureAwait(false);
        }
    }

    public async Task<EpisodeIngestResult> RecordEpisodeAsync(
        string brainId,
        MemoryEpisodeInput episode,
        IRelateGraph? graph = null,
        string? memoryId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(episode);
        if (episode.Chunks is not { Length: > 0 })
        {
            return new EpisodeIngestResult(episode.EpisodeId, 0, 0, [], [], []);
        }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.ingest.episode");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.episode_id", episode.EpisodeId);
        activity?.SetTag("memory.kind", episode.Kind.ToString());

        var resolvedMemoryId = string.IsNullOrWhiteSpace(memoryId)
            ? IMemoryEntry.NormalizeKey($"ep:{episode.EpisodeId}")
            : IMemoryEntry.NormalizeKey(memoryId);
        var kindTag = ToKindTag(episode.Kind);
        var trustTag = ToTrustTag(episode.Trust);
        var participants = NormalizeParticipants(
            episode.Participants,
            [.. episode.Chunks.Select(static c => string.IsNullOrWhiteSpace(c.SpeakerName) ? c.SpeakerId : c.SpeakerName)]);

        var windows = BuildChunkWindows(episode.Chunks);
        var chunkDocs = new VectorMemoryDocument[windows.Count];
        for (var i = 0; i < windows.Count; i++)
        {
            var win = windows[i];
            chunkDocs[i] = new VectorMemoryDocument(
                Id: DeterministicId("ep-chunk", brainId, episode.EpisodeId, i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                Kind: kindTag,
                Title: episode.Title,
                Text: win.Text,
                OccurredAt: win.At,
                Participants: participants,
                ConversationId: episode.ConversationId,
                Speaker: win.PrimarySpeaker,
                Trust: trustTag,
                MemoryId: resolvedMemoryId);
        }
        if (chunkDocs.Length > 0)
        {
            await vectorIndex.UpsertBatchAsync(new DigitalBrain.BrainId(brainId), IVectorMemoryIndex.TranscriptChunksCollection, chunkDocs, ct).ConfigureAwait(false);
        }

        var decisions = ExtractDecisions(episode.Chunks);
        var actions = ExtractActions(episode.Chunks);
        // Trust invariant: ONLY owner-authored utterances may extract personal preferences!
        var ownerPreferences = ExtractOwnerPreferences(episode.Chunks);

        var summaryText = BuildStructuredSummary(episode, participants, decisions, actions);
        var summaryDoc = new VectorMemoryDocument(
            Id: DeterministicId("ep-sum", brainId, episode.EpisodeId),
            Kind: kindTag,
            Title: episode.Title,
            Text: summaryText,
            OccurredAt: episode.EndedAt != default ? episode.EndedAt : episode.StartedAt,
            Participants: participants,
            ConversationId: episode.ConversationId,
            Trust: trustTag,
            MemoryId: resolvedMemoryId);
        await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.EpisodicSummariesCollection, summaryDoc, ct).ConfigureAwait(false);

        if (graph is not null)
        {
            await UpsertEpisodeGraphAsync(brainId, resolvedMemoryId, episode, kindTag, summaryText, participants, decisions, actions, ownerPreferences, graph, ct).ConfigureAwait(false);
        }

        return new EpisodeIngestResult(
            EpisodeId: episode.EpisodeId,
            SummaryVectorsUpserted: 1,
            TranscriptChunksUpserted: windows.Count,
            Decisions: decisions,
            ActionItems: actions,
            LearnedOwnerPreferences: ownerPreferences);
    }

    /// <summary>
    /// Time-aware pre-turn recall combining Qdrant hybrid episodic/chunk search (honoring temporal cues like
    /// "today", "yesterday", "this week", "сегодня", "вчера") with RelateDB Cypher 25 graph context.
    /// </summary>
    public async Task<PersonalTurnContext> BuildTurnContextAsync(
        string brainId,
        string userQuery,
        DateTimeOffset nowUtc,
        IRelateGraph? graph = null,
        int limit = 8,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        using var activity = MemoryTelemetry.Source.StartActivity("memory.recall.turn_context");
        activity?.SetTag("brain.id", brainId);
        var (from, to, isTemporalQuery) = InferTemporalWindow(userQuery, nowUtc);
        activity?.SetTag("memory.temporal_query", isTemporalQuery);
        var effectiveQuery = NormalizeRecallQuery(userQuery, isTemporalQuery);

        var hits = await vectorIndex.SearchAsync(
            brainId,
            new PersonalMemorySearchRequest(
                Query: effectiveQuery,
                FromIso: from?.ToString("O"),
                ToIso: to?.ToString("O"),
                Limit: Math.Clamp(limit, 1, 20)),
            ct).ConfigureAwait(false);

        // If a temporal window yielded zero hits on a broad question, fall back once without the strict date bound.
        if (hits.Length == 0 && from is not null && !string.IsNullOrWhiteSpace(effectiveQuery))
        {
            hits = await vectorIndex.SearchAsync(
                brainId,
                new PersonalMemorySearchRequest(Query: effectiveQuery, Limit: Math.Clamp(limit, 1, 20)),
                ct).ConfigureAwait(false);
        }

        string[] preferences = [];
        string[] graphFacts = [];
        if (graph is not null)
        {
            (preferences, graphFacts) = await QueryGraphContextAsync(userQuery, graph, ct).ConfigureAwait(false);
        }

        return new PersonalTurnContext(
            LearnedPreferences: preferences,
            GraphContextLines: graphFacts,
            EpisodicHits: hits);
    }

    internal static (DateTimeOffset? From, DateTimeOffset? To, bool IsTemporal) InferTemporalWindow(string? query, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(query)) { return (null, null, false); }
        var lower = query.ToLowerInvariant();
        var startOfToday = new DateTimeOffset(nowUtc.Year, nowUtc.Month, nowUtc.Day, 0, 0, 0, TimeSpan.Zero);

        if (lower.Contains("today", StringComparison.Ordinal) || lower.Contains("сегодня", StringComparison.Ordinal))
        {
            return (startOfToday.AddHours(-6), nowUtc.AddHours(6), true);
        }

        if (lower.Contains("yesterday", StringComparison.Ordinal) || lower.Contains("вчера", StringComparison.Ordinal))
        {
            return (startOfToday.AddDays(-1).AddHours(-6), startOfToday.AddHours(6), true);
        }

        if (lower.Contains("this week", StringComparison.Ordinal)
            || lower.Contains("last week", StringComparison.Ordinal)
            || lower.Contains("на этой неделе", StringComparison.Ordinal)
            || lower.Contains("на прошлой неделе", StringComparison.Ordinal))
        {
            return (startOfToday.AddDays(-10), nowUtc.AddHours(6), true);
        }

        return (null, null, false);
    }

    private static string NormalizeRecallQuery(string? query, bool isTemporal)
    {
        if (string.IsNullOrWhiteSpace(query)) { return string.Empty; }
        if (!isTemporal) { return query.Trim(); }
        // When the user asks a pure temporal meta-question ("what did we talk about today?"), ensure broad episodic terms match.
        return query.Trim() + " call conversation summary discussed";
    }

    private async Task<(string[] Preferences, string[] GraphFacts)> QueryGraphContextAsync(
        string? query,
        IRelateGraph graph,
        CancellationToken ct)
    {
        var prefs = new List<string>();
        var facts = new List<string>();
        try
        {
            var prefRes = await graph.QueryRead(
                "MATCH (p:Preference) WHERE NOT ()-[:SUPERSEDES]->(p) RETURN p.text AS text ORDER BY coalesce(p.updatedAt, p.recordedAt) DESC LIMIT 8",
                maxRows: 8,
                ct: ct).ConfigureAwait(false);
            if (prefRes.Succeeded)
            {
                foreach (var row in prefRes.Rows)
                {
                    if (row.TryGetValue("text", out var t) && t?.ToString() is { Length: > 0 } text)
                    {
                        prefs.Add(text);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                var tokens = LocalHybridVectorMemoryIndex.TokenizeBilingual(query)
                    .Where(static t => t.Length >= 3)
                    .OrderByDescending(static t => t.Length)
                    .Take(5)
                    .ToArray();
                if (tokens.Length > 0)
                {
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
                                var line = $"{title}: {summary}".Trim(' ', ':');
                                if (!facts.Contains(line, StringComparer.Ordinal))
                                {
                                    facts.Add(line);
                                }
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
                                var line = string.IsNullOrWhiteSpace(clipped) ? title! : $"{title}: {clipped}";
                                if (!facts.Contains(line, StringComparer.Ordinal))
                                {
                                    facts.Add(line);
                                }
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRelateContextQuerySkipped(_logger, ex);
        }

        return ([.. prefs], [.. facts.Take(6)]);
    }

    private async Task UpsertGraphTurnMetadataAsync(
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
            var occurredIso = chunk.OccurredAt.ToString("O");
            await graph.UpsertNodeAsync("Memory", "memoryId", memoryId, new Dictionary<string, object?>
            {
                ["memoryId"] = memoryId,
                ["kind"] = kindTag,
                ["title"] = title,
                ["occurredAt"] = occurredIso,
                ["occurredAtMs"] = chunk.OccurredAt.ToUnixTimeMilliseconds(),
            }, ct).ConfigureAwait(false);
            await graph.UpsertNodeAsync("Episode", "id", epKey, new Dictionary<string, object?>
            {
                ["memoryId"] = memoryId,
                ["title"] = title,
                ["kind"] = kindTag,
                ["conversationId"] = conversationId,
                ["occurredAt"] = occurredIso,
            }, ct).ConfigureAwait(false);
            await graph.UpsertRelationshipAsync("Memory", "memoryId", memoryId, "MEMORY_OF", "Episode", "id", epKey, ct: ct).ConfigureAwait(false);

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

            if (chunk.IsOwner)
            {
                foreach (var pref in ExtractOwnerPreferences([chunk]))
                {
                    var prefId = DeterministicId("pref", brainId, pref.ToLowerInvariant());
                    await graph.UpsertNodeAsync("Preference", "id", prefId, new Dictionary<string, object?>
                    {
                        ["text"] = pref,
                        ["updatedAt"] = chunk.OccurredAt.ToString("O"),
                    }, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogTurnGraphUpsertSkipped(_logger, ex);
        }
    }

    private async Task UpsertEpisodeGraphAsync(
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
            var occurredIso = occurredAt.ToString("O");
            await graph.UpsertNodeAsync("Memory", "memoryId", memoryId, new Dictionary<string, object?>
            {
                ["memoryId"] = memoryId,
                ["kind"] = kindTag,
                ["title"] = episode.Title,
                ["occurredAt"] = occurredIso,
                ["occurredAtMs"] = occurredAt.ToUnixTimeMilliseconds(),
            }, ct).ConfigureAwait(false);
            await graph.UpsertNodeAsync("Episode", "id", epKey, new Dictionary<string, object?>
            {
                ["memoryId"] = memoryId,
                ["title"] = episode.Title,
                ["kind"] = kindTag,
                ["conversationId"] = episode.ConversationId,
                ["summary"] = summaryText,
                ["occurredAt"] = occurredIso,
            }, ct).ConfigureAwait(false);
            await graph.UpsertRelationshipAsync("Memory", "memoryId", memoryId, "MEMORY_OF", "Episode", "id", epKey, ct: ct).ConfigureAwait(false);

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

            foreach (var dec in decisions)
            {
                var decId = DeterministicId("dec", epKey, dec);
                await graph.UpsertNodeAsync("Decision", "id", decId, new Dictionary<string, object?> { ["text"] = dec }, ct).ConfigureAwait(false);
                await graph.UpsertRelationshipAsync("Episode", "id", epKey, "PRODUCED_DECISION", "Decision", "id", decId, ct: ct).ConfigureAwait(false);
            }

            foreach (var act in actions)
            {
                var actId = DeterministicId("act", epKey, act);
                await graph.UpsertNodeAsync("ActionItem", "id", actId, new Dictionary<string, object?>
                {
                    ["text"] = act,
                    ["status"] = "open",
                }, ct).ConfigureAwait(false);
                await graph.UpsertRelationshipAsync("Episode", "id", epKey, "PRODUCED_ACTION", "ActionItem", "id", actId, ct: ct).ConfigureAwait(false);
            }

            foreach (var pref in ownerPreferences)
            {
                var prefId = DeterministicId("pref", brainId, pref.ToLowerInvariant());
                await graph.UpsertNodeAsync("Preference", "id", prefId, new Dictionary<string, object?>
                {
                    ["text"] = pref,
                    ["updatedAt"] = occurredIso,
                }, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEpisodeGraphUpsertSkipped(_logger, ex);
        }
    }

    private static List<(string Text, DateTimeOffset At, string PrimarySpeaker)> BuildChunkWindows(IReadOnlyList<MemoryTurnChunkInput> chunks)
    {
        var result = new List<(string, DateTimeOffset, string)>();
        var sb = new StringBuilder();
        DateTimeOffset windowAt = chunks[0].OccurredAt;
        var primarySpeaker = string.IsNullOrWhiteSpace(chunks[0].SpeakerName) ? chunks[0].SpeakerId : chunks[0].SpeakerName;

        foreach (var chunk in chunks)
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            var speaker = string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();
            var line = $"[{chunk.OccurredAt:HH:mm} {speaker}]: {chunk.Text.Trim()}";
            if (sb.Length > 0 && sb.Length + line.Length + 1 > MaxChunkChars)
            {
                result.Add((sb.ToString().TrimEnd(), windowAt, primarySpeaker));
                sb.Clear();
                windowAt = chunk.OccurredAt;
                primarySpeaker = speaker;
            }
            sb.AppendLine(line);
        }

        if (sb.Length > 0)
        {
            result.Add((sb.ToString().TrimEnd(), windowAt, primarySpeaker));
        }

        return result;
    }

    private static string BuildStructuredSummary(
        MemoryEpisodeInput episode,
        string[] participants,
        string[] decisions,
        string[] actions)
    {
        var sb = new StringBuilder();
        sb.Append(episode.Title).Append(" (").Append(episode.StartedAt.ToString("yyyy-MM-dd HH:mm")).Append(')');
        if (participants.Length > 0)
        {
            sb.Append(" · Participants: ").Append(string.Join(", ", participants));
        }
        sb.AppendLine();

        foreach (var chunk in episode.Chunks.Take(12))
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            var speaker = string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();
            var text = chunk.Text.Trim();
            if (text.Length > 220) { text = text[..220] + "…"; }
            sb.Append("- ").Append(speaker).Append(": ").AppendLine(text);
        }

        if (decisions.Length > 0)
        {
            sb.Append("Decisions: ").AppendLine(string.Join("; ", decisions));
        }
        if (actions.Length > 0)
        {
            sb.Append("Action items: ").AppendLine(string.Join("; ", actions));
        }

        return sb.ToString().Trim();
    }

    internal static string[] ExtractOwnerPreferences(IEnumerable<MemoryTurnChunkInput> chunks)
    {
        var list = new List<string>();
        foreach (var chunk in chunks)
        {
            if (!chunk.IsOwner || string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            foreach (var sentence in SplitSentences(chunk.Text))
            {
                if (PreferenceCueRegex().IsMatch(sentence) && sentence.Length is >= 10 and <= 240)
                {
                    if (!list.Contains(sentence, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(sentence);
                    }
                }
            }
        }
        return [.. list];
    }

    internal static string[] ExtractDecisions(IEnumerable<MemoryTurnChunkInput> chunks)
    {
        var list = new List<string>();
        foreach (var chunk in chunks)
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            foreach (var sentence in SplitSentences(chunk.Text))
            {
                if (DecisionCueRegex().IsMatch(sentence) && sentence.Length is >= 10 and <= 240)
                {
                    var attributed = $"{(string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName)}: {sentence}";
                    if (!list.Contains(attributed, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(attributed);
                    }
                }
            }
        }
        return [.. list.Take(10)];
    }

    internal static string[] ExtractActions(IEnumerable<MemoryTurnChunkInput> chunks)
    {
        var list = new List<string>();
        foreach (var chunk in chunks)
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            foreach (var sentence in SplitSentences(chunk.Text))
            {
                if (ActionCueRegex().IsMatch(sentence) && sentence.Length is >= 10 and <= 240)
                {
                    var attributed = $"{(string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName)}: {sentence}";
                    if (!list.Contains(attributed, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(attributed);
                    }
                }
            }
        }
        return [.. list.Take(10)];
    }

    private static IEnumerable<string> SplitSentences(string text)
        => text.Split(['\n', '\r', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string[] NormalizeParticipants(string[]? explicitList, params string[] extra)
        => [.. (explicitList ?? [])
            .Concat(extra)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(static p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string ToKindTag(MemorySourceKind kind) => kind switch
    {
        MemorySourceKind.AssistantChat => "assistant_chat",
        MemorySourceKind.FriendChat => "friend_chat",
        MemorySourceKind.VoiceVideoCall => "call",
        MemorySourceKind.PlaudRecording => "recording",
        MemorySourceKind.CalendarMeeting => "meeting",
        _ => "episode",
    };

    private static string ToTrustTag(MemoryTrustLevel trust) => trust switch
    {
        MemoryTrustLevel.OwnerDirect => "owner_direct",
        MemoryTrustLevel.SharedParticipant => "shared_participant",
        _ => "imported_history",
    };

    private static string DeterministicId(params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)));
        return Convert.ToHexStringLower(bytes[..16]);
    }

    [GeneratedRegex(@"\b(?:i prefer|my preference|i always|please always|never use|i work on|my role is|remember that i|я предпочитаю|мне нравится|запомни что я|я работаю над)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PreferenceCueRegex();

    [GeneratedRegex(@"\b(?:we decided|let's go with|agreed to|decision:|решили|договорились)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DecisionCueRegex();

    [GeneratedRegex(@"\b(?:i will|i'll|todo:|action item:|need to send|follow up|я отправлю|я сделаю|нужно сделать)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ActionCueRegex();

    [LoggerMessage(Level = LogLevel.Debug, Message = "EpisodeMemoryPipeline RelateDB context query skipped")]
    private static partial void LogRelateContextQuerySkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "EpisodeMemoryPipeline turn graph upsert skipped")]
    private static partial void LogTurnGraphUpsertSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "EpisodeMemoryPipeline episode graph upsert skipped")]
    private static partial void LogEpisodeGraphUpsertSkipped(ILogger logger, Exception error);
}
