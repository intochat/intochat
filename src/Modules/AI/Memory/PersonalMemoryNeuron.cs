using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI;

[ExportableState]
internal sealed record PersonalMemoryCatalogState
{
    public long Revision { get; init; }
    public MemoryCatalogHeader[] Entries { get; init; } = [];
}

/// <summary>
/// Unified personal memory coordinator (<c>ai.personal-memory</c>):
/// - Stores each individual memory item as its own authoritative <see cref="IMemoryEntry"/> grain Blob (<c>os-state</c> on Cloud, file grain store locally).
/// - Maintains a lightweight catalog manifest of <see cref="MemoryCatalogHeader"/> pointers for O(1) listing, Settings UI browsing, and full index rebuilds.
/// - Projects search vectors + <c>MemoryId</c> pointers into Qdrant (<see cref="IVectorMemoryIndex"/>) and entity links into RelateDB (<see cref="IRelateGraph"/>).
/// </summary>
[Neuron("ai.personal-memory", State = "personal-memory-catalog")]
internal sealed class PersonalMemoryNeuron : Neuron<PersonalMemoryCatalogState>, IPersonalMemory
{
    private const int BatchConcurrency = 16;
    private readonly IVectorMemoryIndex _index;
    private readonly EpisodeMemoryPipeline _pipeline;
    private readonly EdgeAuthority? _edgeAuthority;

    public PersonalMemoryNeuron(
        IVectorMemoryIndex? index = null,
        EdgeAuthority? edgeAuthority = null)
    {
        _index = index ?? new LocalHybridVectorMemoryIndex();
        _pipeline = new EpisodeMemoryPipeline(_index);
        _edgeAuthority = edgeAuthority;
    }

    private IDisposable? EnterModuleScope()
        => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    public Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default)
        => _index.SearchAsync(Id.Brain.Value, request, ct);

    public async Task<MemoryEntryRecord?> ReadEntry(string memoryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(memoryId)) { return null; }
        var normalized = IMemoryEntry.NormalizeKey(memoryId);
        return Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, normalized))
            ? await Brain.Get<IMemoryEntry>(normalized).Read(ct).ConfigureAwait(true)
            : null;
    }

    public Task<MemoryCatalogHeader[]> ListEntries(string? kind = null, int skip = 0, int take = 100, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        IEnumerable<MemoryCatalogHeader> query = State.Entries;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            var filter = kind.Trim();
            query = query.Where(h =>
                string.Equals(h.Kind.ToString(), filter, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ToKindTag(h.Kind), filter, StringComparison.OrdinalIgnoreCase));
        }

        var ordered = query
            .OrderByDescending(static h => h.OccurredAt)
            .ThenByDescending(static h => h.Importance)
            .Skip(Math.Max(0, skip))
            .Take(Math.Clamp(take, 1, 1_000))
            .ToArray();
        return Task.FromResult(ordered);
    }

    public async Task<MemoryEntryRecord> SaveEntry(string memoryId, MemoryEntryWrite entry, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(memoryId);
        ArgumentNullException.ThrowIfNull(entry);

        var normalizedId = IMemoryEntry.NormalizeKey(memoryId);
        var record = await WriteEntryGrainOrSynthesizeAsync(normalizedId, entry, ct).ConfigureAwait(true);

        await UpsertCatalogHeadersAsync([ToHeader(record)]).ConfigureAwait(true);
        await ProjectRecordsToIndexesAsync([record], graphEntities: null, graphLinks: null, flushGraph: false, ct).ConfigureAwait(true);
        return record;
    }

    public async Task<int> SaveBatch(
        MemoryBatchItem[] entries,
        MemoryEntity[]? graphEntities = null,
        MemoryLink[]? graphLinks = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Length is 0 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(entries), "SaveBatch accepts 1-256 memory items per call.");
        }

        var records = new MemoryEntryRecord[entries.Length];
        for (var offset = 0; offset < entries.Length; offset += BatchConcurrency)
        {
            var sliceLen = Math.Min(BatchConcurrency, entries.Length - offset);
            var tasks = new Task<MemoryEntryRecord>[sliceLen];
            for (var i = 0; i < sliceLen; i++)
            {
                var item = entries[offset + i];
                var cleanId = IMemoryEntry.NormalizeKey(item.MemoryId);
                tasks[i] = WriteEntryGrainOrSynthesizeAsync(cleanId, item.Entry, ct);
            }

            var completed = await Task.WhenAll(tasks).ConfigureAwait(true);
            Array.Copy(completed, 0, records, offset, sliceLen);
        }

        await UpsertCatalogHeadersAsync([.. records.Select(ToHeader)]).ConfigureAwait(true);
        await ProjectRecordsToIndexesAsync(records, graphEntities, graphLinks, flushGraph: true, ct).ConfigureAwait(true);
        return records.Length;
    }

    public async Task<bool> ForgetEntry(string memoryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(memoryId)) { return false; }

        var normalizedId = IMemoryEntry.NormalizeKey(memoryId);
        var forgotten = false;
        if (Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, normalizedId)))
        {
            forgotten = await Brain.Get<IMemoryEntry>(normalizedId).Forget(ct).ConfigureAwait(true);
        }

        var remaining = State.Entries
            .Where(h => !string.Equals(h.MemoryId, normalizedId, StringComparison.Ordinal))
            .ToArray();
        if (remaining.Length != State.Entries.Length)
        {
            forgotten = true;
            await Store(new PersonalMemoryCatalogState
            {
                Revision = State.Revision + 1,
                Entries = remaining,
            }).ConfigureAwait(true);
        }

        await _index.DeleteByMemoryIdAsync(Id.Brain.Value, normalizedId, ct).ConfigureAwait(true);

        using var scope = EnterModuleScope();
        if (TryGetGraph() is { } graph)
        {
            try
            {
                await graph.Mutate(
                    "MATCH (n) WHERE n.memoryId = $id DETACH DELETE n",
                    new Dictionary<string, object?> { ["id"] = normalizedId },
                    ct).ConfigureAwait(true);
                await graph.FlushCheckpointAsync(ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                GetLogger().LogSwallowed(ex, "RelateDB node cleanup on ForgetEntry skipped.");
            }
        }

        return forgotten;
    }

    public async Task<int> RebuildIndexes(CancellationToken ct = default)
    {
        RequireSameBrain();
        if (!Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, IMemoryEntry.DefaultKey)))
        {
            return 0;
        }

        var rebuilt = 0;
        foreach (var batch in State.Entries.Chunk(64))
        {
            var records = new List<MemoryEntryRecord>(batch.Length);
            foreach (var header in batch)
            {
                var rec = await Brain.Get<IMemoryEntry>(header.MemoryId).Read(ct).ConfigureAwait(true);
                if (rec is { Deleted: false })
                {
                    records.Add(rec);
                }
            }

            if (records.Count > 0)
            {
                await ProjectRecordsToIndexesAsync(records, graphEntities: null, graphLinks: null, flushGraph: true, ct).ConfigureAwait(true);
                rebuilt += records.Count;
            }
        }
        return rebuilt;
    }

    public async Task RecordTurnChunk(
        string conversationId,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[]? participants = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (string.IsNullOrWhiteSpace(chunk.Text)) { return; }

        var memoryId = IMemoryEntry.NormalizeKey($"conv:{conversationId}");
        var speaker = string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();
        var effectiveTitle = string.IsNullOrWhiteSpace(title) ? $"Conversation ({chunk.OccurredAt:yyyy-MM-dd})" : title.Trim();
        var utterance = new MemoryUtterance(chunk.ChunkId, chunk.SpeakerId, speaker, chunk.IsOwner, chunk.Text.Trim(), chunk.OccurredAt);

        var entryWrite = new MemoryEntryWrite(
            Kind: MapSourceKind(kind),
            Trust: trust,
            Title: effectiveTitle,
            Summary: ClipSummary($"{speaker}: {chunk.Text.Trim()}"),
            OccurredAt: chunk.OccurredAt,
            ConversationId: conversationId,
            Participants: participants,
            Transcript: [utterance]);

        var record = await WriteEntryGrainOrSynthesizeAsync(memoryId, entryWrite, ct).ConfigureAwait(true);
        await UpsertCatalogHeadersAsync([ToHeader(record)]).ConfigureAwait(true);

        using var scope = EnterModuleScope();
        await _pipeline.RecordInstantTurnChunkAsync(
            Id.Brain.Value,
            conversationId,
            kind,
            trust,
            effectiveTitle,
            chunk,
            participants,
            TryGetGraph(),
            memoryId,
            ct).ConfigureAwait(true);
    }

    public async Task<EpisodeIngestResult> RecordEpisode(MemoryEpisodeInput episode, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episode);
        var memoryId = IMemoryEntry.NormalizeKey($"ep:{episode.EpisodeId}");
        var decisions = EpisodeMemoryPipeline.ExtractDecisions(episode.Chunks ?? []);
        var actions = EpisodeMemoryPipeline.ExtractActions(episode.Chunks ?? []);
        var utterances = (episode.Chunks ?? [])
            .Where(static c => !string.IsNullOrWhiteSpace(c.Text))
            .Select(static c => new MemoryUtterance(
                c.ChunkId,
                c.SpeakerId,
                string.IsNullOrWhiteSpace(c.SpeakerName) ? c.SpeakerId : c.SpeakerName.Trim(),
                c.IsOwner,
                c.Text.Trim(),
                c.OccurredAt))
            .ToArray();

        var occurredAt = episode.EndedAt != default ? episode.EndedAt : episode.StartedAt;
        var summaryPreview = BuildEpisodePreview(episode.Title, utterances, decisions, actions);
        var entryWrite = new MemoryEntryWrite(
            Kind: MapSourceKind(episode.Kind),
            Trust: episode.Trust,
            Title: string.IsNullOrWhiteSpace(episode.Title) ? episode.EpisodeId : episode.Title.Trim(),
            Summary: summaryPreview,
            OccurredAt: occurredAt,
            SourceRef: episode.EpisodeId,
            ConversationId: episode.ConversationId,
            Participants: episode.Participants,
            Decisions: decisions,
            ActionItems: actions,
            Transcript: utterances);

        var savedRecord = await WriteEntryGrainOrSynthesizeAsync(memoryId, entryWrite, ct).ConfigureAwait(true);
        await UpsertCatalogHeadersAsync([ToHeader(savedRecord)]).ConfigureAwait(true);

        using var scope = EnterModuleScope();
        var graph = TryGetGraph();
        var result = await _pipeline.RecordEpisodeAsync(Id.Brain.Value, episode, graph, memoryId, ct).ConfigureAwait(true);
        if (result.LearnedOwnerPreferences.Length > 0 && Context.ClassOf(IWorkingMemory.NeuronType) is not null)
        {
            await SyncLearnedPreferencesToWorkingMemoryAsync(result.LearnedOwnerPreferences).ConfigureAwait(true);
        }
        return result;
    }

    public Task<PersonalTurnContext> BuildTurnContext(string query, int limit = 8, CancellationToken ct = default)
        => _pipeline.BuildTurnContextAsync(Id.Brain.Value, query, Context.Time.GetUtcNow(), TryGetGraph(), limit, ct);

    public async Task<int> Index(MemoryCollection collection, MemoryDocument[] documents, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Length is 0 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(documents), "Index 1-256 documents per call.");
        }

        if (collection == MemoryCollection.Summaries)
        {
            var batch = documents.Select(static d =>
            {
                var entryKind = d.MeetingEventRef is { Length: > 0 }
                    ? MemoryEntryKind.CalendarMeeting
                    : d.RecordingFileId is { Length: > 0 }
                        ? MemoryEntryKind.PlaudRecording
                        : MemoryEntryKind.ChatEpisode;
                var memId = d.RecordingFileId is { Length: > 0 } rf
                    ? $"plaud:{rf}"
                    : d.MeetingEventRef is { Length: > 0 } me
                        ? $"cal:{me}"
                        : d.Id;
                return new MemoryBatchItem(
                    memId,
                    new MemoryEntryWrite(
                        Kind: entryKind,
                        Trust: MemoryTrustLevel.ImportedHistory,
                        Title: d.Title,
                        Summary: d.Text,
                        OccurredAt: d.OccurredAt ?? DateTimeOffset.UtcNow,
                        SourceRef: d.RecordingFileId ?? d.MeetingEventRef ?? d.Id,
                        MeetingEventRef: d.MeetingEventRef,
                        RecordingFileId: d.RecordingFileId,
                        Language: d.Language,
                        Participants: d.Participants));
            }).ToArray();

            return await SaveBatch(batch, ct: ct).ConfigureAwait(true);
        }

        var vectorDocs = documents.Select(static d =>
        {
            var pointerId = d.RecordingFileId is { Length: > 0 } rf
                ? IMemoryEntry.NormalizeKey($"plaud:{rf}")
                : d.MeetingEventRef is { Length: > 0 } me
                    ? IMemoryEntry.NormalizeKey($"cal:{me}")
                    : IMemoryEntry.NormalizeKey(d.Id);
            return new VectorMemoryDocument(
                d.Id,
                d.Kind,
                d.Title,
                d.Text,
                d.OccurredAt,
                RecordingFileId: d.RecordingFileId,
                MeetingEventRef: d.MeetingEventRef,
                Participants: d.Participants,
                Language: d.Language,
                Trust: "imported_history",
                MemoryId: pointerId);
        }).ToArray();

        await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.TranscriptChunksCollection, vectorDocs, ct).ConfigureAwait(true);
        return documents.Length;
    }

    public async Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nameOrEmail)) { return null; }
        var query = nameOrEmail.Trim().TrimStart('@');

        var hitsTask = _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: string.Empty,
            Person: query,
            Limit: 10), ct);

        string? graphName = null;
        string? graphEmail = null;
        string? graphOrg = null;
        string[] openCommitments = [];

        if (TryGetGraph() is { } graph)
        {
            try
            {
                const string cypher = """
                    MATCH (p:Person)
                    WHERE toLower(coalesce(p.name, '')) CONTAINS $q OR toLower(coalesce(p.email, '')) CONTAINS $q
                    OPTIONAL MATCH (p)-[:AFFILIATED_WITH]->(o:Organization)
                    OPTIONAL MATCH (a:ActionItem {status: 'open'})-[:ASSIGNED_TO]->(p)
                    RETURN p.name AS name, p.email AS email, o.name AS org, collect(DISTINCT a.text) AS commitments
                    LIMIT 5
                    """;
                var res = await graph.QueryRead(cypher, new Dictionary<string, object?> { ["q"] = query.ToLowerInvariant() }, maxRows: 5, ct: ct).ConfigureAwait(true);
                if (res.Succeeded && res.Rows.Count > 0)
                {
                    var row = res.Rows[0];
                    graphName = row.TryGetValue("name", out var n) ? n?.ToString() : null;
                    graphEmail = row.TryGetValue("email", out var e) ? e?.ToString() : null;
                    graphOrg = row.TryGetValue("org", out var o) ? o?.ToString() : null;
                    if (row.TryGetValue("commitments", out var c))
                    {
                        openCommitments = ExtractStringArray(c);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                GetLogger().LogSwallowed(ex, "RelateDB PersonBrief lookup skipped.");
            }
        }

        var hits = await hitsTask.ConfigureAwait(true);
        if (hits.Length == 0 && graphName is null && graphEmail is null) { return null; }

        var uniqueMeetings = hits
            .GroupBy(static h => h.MeetingEventRef ?? h.RecordingFileId ?? h.MemoryId ?? h.Title, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g.First())
            .ToArray();

        return new PersonBriefResult(
            Name: graphName ?? nameOrEmail.Trim(),
            Email: graphEmail ?? (nameOrEmail.Contains('@') && nameOrEmail.Contains('.') ? nameOrEmail.Trim() : null),
            Organization: graphOrg,
            SharedMeetingCount: uniqueMeetings.Length,
            RecentMeetings: [.. uniqueMeetings.Take(5).Select(static h => h.Title)],
            OpenCommitments: openCommitments);
    }

    public async Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileId)) { return null; }
        var cleanId = fileId.Trim();

        // 1. Primary Authoritative Source of Truth: the per-recording IMemoryEntry grain Blob!
        var entryKey = IMemoryEntry.NormalizeKey(cleanId.StartsWith("plaud:", StringComparison.OrdinalIgnoreCase) ? cleanId : $"plaud:{cleanId}");
        MemoryEntryRecord? authoritative = null;
        if (Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, entryKey)))
        {
            authoritative = await Brain.Get<IMemoryEntry>(entryKey).Read(ct).ConfigureAwait(true);
        }

        var hitsTask = _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: cleanId,
            Limit: 5), ct);

        string? graphTitle = null;
        string? graphSummary = null;
        string[] decisions = authoritative?.Decisions ?? [];
        string[] actionItems = authoritative?.ActionItems ?? [];

        if (TryGetGraph() is { } graph)
        {
            try
            {
                const string cypher = """
                    MATCH (r:Recording {fileId: $fileId})
                    OPTIONAL MATCH (r)-[:PRODUCED_DECISION]->(d:Decision)
                    OPTIONAL MATCH (r)-[:PRODUCED_ACTION]->(a:ActionItem)
                    RETURN r.title AS title, r.summary AS summary, collect(DISTINCT d.text) AS decisions, collect(DISTINCT a.text) AS actions
                    LIMIT 1
                    """;
                var res = await graph.QueryRead(cypher, new Dictionary<string, object?> { ["fileId"] = cleanId }, maxRows: 1, ct: ct).ConfigureAwait(true);
                if (res.Succeeded && res.Rows.Count > 0)
                {
                    var row = res.Rows[0];
                    graphTitle = row.TryGetValue("title", out var t) ? t?.ToString() : null;
                    graphSummary = row.TryGetValue("summary", out var s) ? s?.ToString() : null;
                    if (decisions.Length == 0 && row.TryGetValue("decisions", out var d))
                    {
                        decisions = ExtractStringArray(d);
                    }
                    if (actionItems.Length == 0 && row.TryGetValue("actions", out var a))
                    {
                        actionItems = ExtractStringArray(a);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                GetLogger().LogSwallowed(ex, "RelateDB ReadRecording lookup skipped.");
            }
        }

        var hits = await hitsTask.ConfigureAwait(true);
        var match = hits.FirstOrDefault(h => string.Equals(h.RecordingFileId, cleanId, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault();
        if (authoritative is null && match is null && graphTitle is null) { return null; }

        string? chapterText = null;
        if (authoritative is { Transcript.Length: > 0 })
        {
            var lines = authoritative.Transcript;
            if (chapterIndex is { } ch && ch >= 0)
            {
                const int chapterLines = 40;
                var start = Math.Min(ch * chapterLines, lines.Length);
                var count = Math.Min(chapterLines, lines.Length - start);
                chapterText = string.Join('\n', lines.Skip(start).Take(count).Select(static u => $"{u.SpeakerName}: {u.Text}"));
            }
            else
            {
                chapterText = string.Join('\n', lines.Take(60).Select(static u => $"{u.SpeakerName}: {u.Text}"));
            }
        }

        return new RecordingReadResult(
            FileId: cleanId,
            Title: authoritative?.Title ?? graphTitle ?? match?.Title ?? cleanId,
            Summary: authoritative?.Summary ?? graphSummary ?? match?.Snippet ?? string.Empty,
            Decisions: decisions,
            ActionItems: actionItems,
            ChapterTranscript: chapterText);
    }

    private async Task<MemoryEntryRecord> WriteEntryGrainOrSynthesizeAsync(
        string normalizedMemoryId,
        MemoryEntryWrite entry,
        CancellationToken ct)
    {
        if (Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, normalizedMemoryId)))
        {
            return await Brain.Get<IMemoryEntry>(normalizedMemoryId).Record(entry, ct).ConfigureAwait(true);
        }

        // Fallback for narrow unit harnesses that register PersonalMemoryNeuron alone without MemoryEntryNeuron.
        var now = Context.Time.GetUtcNow();
        return new MemoryEntryRecord(
            normalizedMemoryId,
            entry.Kind,
            entry.Trust,
            string.IsNullOrWhiteSpace(entry.Scope) ? "owner" : entry.Scope.Trim(),
            entry.Title.Trim(),
            string.IsNullOrWhiteSpace(entry.Summary) ? entry.Title.Trim() : entry.Summary.Trim(),
            entry.OccurredAt == default ? now : entry.OccurredAt)
        {
            Importance = Math.Clamp(entry.Importance, 1, 10),
            SourceRef = entry.SourceRef,
            MeetingEventRef = entry.MeetingEventRef,
            RecordingFileId = entry.RecordingFileId,
            ConversationId = entry.ConversationId,
            Language = entry.Language,
            Participants = entry.Participants ?? [],
            Decisions = entry.Decisions ?? [],
            ActionItems = entry.ActionItems ?? [],
            Topics = entry.Topics ?? [],
            Transcript = entry.Transcript ?? [],
            UpdatedAt = now,
        };
    }

    private async Task UpsertCatalogHeadersAsync(IReadOnlyList<MemoryCatalogHeader> incoming)
    {
        if (incoming.Count == 0) { return; }

        var byId = new Dictionary<string, MemoryCatalogHeader>(State.Entries.Length + incoming.Count, StringComparer.Ordinal);
        foreach (var existing in State.Entries)
        {
            byId[existing.MemoryId] = existing;
        }
        foreach (var header in incoming)
        {
            byId[header.MemoryId] = header;
        }

        var nextEntries = byId.Values
            .OrderByDescending(static h => h.OccurredAt)
            .ToArray();
        await Store(new PersonalMemoryCatalogState
        {
            Revision = State.Revision + 1,
            Entries = nextEntries,
        }).ConfigureAwait(true);
    }

    private async Task ProjectRecordsToIndexesAsync(
        IReadOnlyList<MemoryEntryRecord> records,
        MemoryEntity[]? graphEntities,
        MemoryLink[]? graphLinks,
        bool flushGraph,
        CancellationToken ct)
    {
        var summaryDocs = new List<VectorMemoryDocument>(records.Count);
        var chunkDocs = new List<VectorMemoryDocument>();

        foreach (var rec in records)
        {
            var kindTag = ToKindTag(rec.Kind);
            var trustTag = ToTrustTag(rec.Trust);
            summaryDocs.Add(new VectorMemoryDocument(
                Id: $"sum:{rec.MemoryId}",
                Kind: kindTag,
                Title: rec.Title,
                Text: rec.Summary,
                OccurredAt: rec.OccurredAt,
                RecordingFileId: rec.RecordingFileId,
                MeetingEventRef: rec.MeetingEventRef,
                Participants: rec.Participants,
                Language: rec.Language,
                ConversationId: rec.ConversationId,
                Trust: trustTag,
                MemoryId: rec.MemoryId));

            if (rec.Transcript.Length > 0)
            {
                var windows = BuildUtteranceWindows(rec.Transcript);
                for (var i = 0; i < windows.Count; i++)
                {
                    var win = windows[i];
                    chunkDocs.Add(new VectorMemoryDocument(
                        Id: $"chk:{rec.MemoryId}:{i}",
                        Kind: kindTag,
                        Title: rec.Title,
                        Text: win.Text,
                        OccurredAt: win.At,
                        RecordingFileId: rec.RecordingFileId,
                        MeetingEventRef: rec.MeetingEventRef,
                        Participants: rec.Participants,
                        Language: rec.Language,
                        ConversationId: rec.ConversationId,
                        Speaker: win.PrimarySpeaker,
                        Trust: trustTag,
                        MemoryId: rec.MemoryId));
                }
            }
        }

        if (summaryDocs.Count > 0)
        {
            await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.EpisodicSummariesCollection, summaryDocs, ct).ConfigureAwait(true);
        }
        foreach (var chunkBatch in chunkDocs.Chunk(128))
        {
            await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.TranscriptChunksCollection, chunkBatch, ct).ConfigureAwait(true);
        }

        using var scope = EnterModuleScope();
        if (TryGetGraph() is { } graph)
        {
            try
            {
                var entities = new List<MemoryEntity>(graphEntities ?? []);
                var links = new List<MemoryLink>(graphLinks ?? []);
                foreach (var rec in records)
                {
                    entities.Add(new MemoryEntity("Memory", "memoryId", rec.MemoryId, new Dictionary<string, object?>
                    {
                        ["memoryId"] = rec.MemoryId,
                        ["kind"] = ToKindTag(rec.Kind),
                        ["title"] = rec.Title,
                        ["occurredAt"] = rec.OccurredAt.ToString("O"),
                        ["occurredAtMs"] = rec.OccurredAt.ToUnixTimeMilliseconds(),
                    }));

                    if (!string.IsNullOrWhiteSpace(rec.MeetingEventRef))
                    {
                        links.Add(new MemoryLink("Memory", "memoryId", rec.MemoryId, "MEMORY_OF", "Meeting", "eventId", rec.MeetingEventRef!));
                    }
                    if (!string.IsNullOrWhiteSpace(rec.RecordingFileId))
                    {
                        links.Add(new MemoryLink("Memory", "memoryId", rec.MemoryId, "MEMORY_OF", "Recording", "fileId", rec.RecordingFileId!));
                    }
                }

                for (var i = 0; i < entities.Count; i += 256)
                {
                    await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(
                        graph,
                        entities.GetRange(i, Math.Min(256, entities.Count - i)),
                        [],
                        ct).ConfigureAwait(true);
                }
                for (var i = 0; i < links.Count; i += 256)
                {
                    await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(
                        graph,
                        [],
                        links.GetRange(i, Math.Min(256, links.Count - i)),
                        ct).ConfigureAwait(true);
                }

                if (flushGraph)
                {
                    await graph.FlushCheckpointAsync(ct).ConfigureAwait(true);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                GetLogger().LogSwallowed(ex, "RelateDB batch projection in PersonalMemoryNeuron skipped.");
            }
        }
    }

    private async Task SyncLearnedPreferencesToWorkingMemoryAsync(string[] learnedPreferences)
    {
        try
        {
            var wm = Brain.Get<IWorkingMemory>(IWorkingMemory.DefaultKey);
            var existing = await wm.GetSlice(WorkingMemorySliceKind.User).ConfigureAwait(true);
            var lines = (existing?.Content ?? string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            var changed = false;
            foreach (var pref in learnedPreferences)
            {
                if (!lines.Contains("- " + pref, StringComparer.OrdinalIgnoreCase))
                {
                    lines.Add("- " + pref);
                    changed = true;
                }
            }
            if (changed)
            {
                var joined = string.Join('\n', lines);
                if (joined.Length > WorkingMemoryNeuron.MaxUserCharacters)
                {
                    joined = joined[^WorkingMemoryNeuron.MaxUserCharacters..];
                }
                await wm.SetSlice(WorkingMemorySliceKind.User, joined).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GetLogger().LogSwallowed(ex, "WorkingMemory preference sync skipped.");
        }
    }

    private IRelateGraph? TryGetGraph()
    {
        if (Context.ClassOf(IRelateGraph.TypeName) is null && Context.ClassOf("relate") is null)
        {
            return null;
        }
        return Brain.Get<IRelateGraph>();
    }

    private static MemoryCatalogHeader ToHeader(MemoryEntryRecord record) => new(
        MemoryId: record.MemoryId,
        Kind: record.Kind,
        Trust: record.Trust,
        Scope: record.Scope,
        Title: record.Title,
        Summary: ClipSummary(record.Summary),
        Importance: record.Importance,
        OccurredAt: record.OccurredAt,
        SourceRef: record.SourceRef ?? record.RecordingFileId ?? record.MeetingEventRef,
        Participants: record.Participants.Length > 0 ? record.Participants : null);

    private static string ClipSummary(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return string.Empty; }
        var trimmed = text.Trim();
        return trimmed.Length <= 320 ? trimmed : trimmed[..320] + "…";
    }

    private static string BuildEpisodePreview(
        string title,
        MemoryUtterance[] utterances,
        string[] decisions,
        string[] actions)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(title))
        {
            sb.AppendLine(title.Trim());
        }
        foreach (var u in utterances.Take(8))
        {
            var t = u.Text.Length <= 200 ? u.Text : u.Text[..200] + "…";
            sb.Append("- ").Append(u.SpeakerName).Append(": ").AppendLine(t);
        }
        if (decisions.Length > 0)
        {
            sb.Append("Decisions: ").AppendLine(string.Join("; ", decisions));
        }
        if (actions.Length > 0)
        {
            sb.Append("Actions: ").AppendLine(string.Join("; ", actions));
        }
        return sb.ToString().Trim();
    }

    private static List<(string Text, DateTimeOffset At, string PrimarySpeaker)> BuildUtteranceWindows(MemoryUtterance[] utterances)
    {
        const int maxChars = 1_800;
        var list = new List<(string, DateTimeOffset, string)>();
        var sb = new StringBuilder();
        var at = utterances[0].OccurredAt;
        var speaker = utterances[0].SpeakerName;

        foreach (var u in utterances)
        {
            if (string.IsNullOrWhiteSpace(u.Text)) { continue; }
            var line = $"[{u.OccurredAt:HH:mm} {u.SpeakerName}]: {u.Text}";
            if (sb.Length > 0 && sb.Length + line.Length + 1 > maxChars)
            {
                list.Add((sb.ToString().TrimEnd(), at, speaker));
                sb.Clear();
                at = u.OccurredAt;
                speaker = u.SpeakerName;
            }
            sb.AppendLine(line);
        }
        if (sb.Length > 0)
        {
            list.Add((sb.ToString().TrimEnd(), at, speaker));
        }
        return list;
    }

    private static MemoryEntryKind MapSourceKind(MemorySourceKind kind) => kind switch
    {
        MemorySourceKind.VoiceVideoCall => MemoryEntryKind.CallEpisode,
        MemorySourceKind.CalendarMeeting => MemoryEntryKind.CalendarMeeting,
        MemorySourceKind.PlaudRecording => MemoryEntryKind.PlaudRecording,
        _ => MemoryEntryKind.ChatEpisode,
    };

    private static string ToKindTag(MemoryEntryKind kind) => kind switch
    {
        MemoryEntryKind.Rule => "rule",
        MemoryEntryKind.Preference => "preference",
        MemoryEntryKind.Fact => "fact",
        MemoryEntryKind.CallEpisode => "call",
        MemoryEntryKind.CalendarMeeting => "meeting",
        MemoryEntryKind.PlaudRecording => "recording",
        _ => "assistant_chat",
    };

    private static string ToTrustTag(MemoryTrustLevel trust) => trust switch
    {
        MemoryTrustLevel.OwnerRule => "owner_rule",
        MemoryTrustLevel.OwnerDirect => "owner_direct",
        MemoryTrustLevel.SharedParticipant => "shared_participant",
        _ => "imported_history",
    };

    private static string[] ExtractStringArray(object? value)
    {
        if (value is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Array } arr)
        {
            var list = new List<string>();
            foreach (var item in arr.EnumerateArray())
            {
                var s = item.ValueKind == System.Text.Json.JsonValueKind.String ? item.GetString() : item.ToString();
                if (!string.IsNullOrWhiteSpace(s)) { list.Add(s); }
            }
            return [.. list];
        }

        if (value is IEnumerable<object?> seq)
        {
            return [.. seq.Select(static x => x?.ToString()).Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s!)];
        }

        return [];
    }
}
