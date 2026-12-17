using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Thin coordinator neuron (<c>ai.personal-memory</c>) delegating catalog domain rules to <see cref="PersonalMemoryCatalogState"/>,
/// projection shaping to <see cref="MemoryProjectionBuilder"/>, and optional RelateDB calls to <see cref="IMemoryGraphPort"/>.
/// </summary>
[Neuron("ai.personal-memory", State = "personal-memory-catalog")]
internal sealed partial class PersonalMemoryNeuron : Neuron<PersonalMemoryCatalogState>, IPersonalMemory
{
    private const int BatchConcurrency = 32;
    private readonly IVectorMemoryIndex _index;
    private readonly EpisodeMemoryPipeline _pipeline;
    private readonly EdgeAuthority? _edgeAuthority;
    private readonly ILogger _logger;

    public PersonalMemoryNeuron(
        IVectorMemoryIndex? index = null,
        EdgeAuthority? edgeAuthority = null,
        ILogger<PersonalMemoryNeuron>? logger = null,
        ILoggerFactory? loggerFactory = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<PersonalMemoryNeuron>.Instance;
        _index = index ?? new LocalHybridVectorMemoryIndex(logger: loggerFactory?.CreateLogger<LocalHybridVectorMemoryIndex>());
        _pipeline = new EpisodeMemoryPipeline(_index, (ILogger?)loggerFactory?.CreateLogger<EpisodeMemoryPipeline>() ?? _logger);
        _edgeAuthority = edgeAuthority;
    }

    private IDisposable? EnterModuleScope()
        => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    private IMemoryGraphPort ResolveGraphPort()
        => TryGetGraph() is { } graph ? new RelateMemoryGraphAdapter(graph, _logger) : IMemoryGraphPort.NoOp;

    public Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default)
        => _index.SearchAsync(Id.Brain.Value, request, ct);

    public async Task<MemoryEntryRecord?> ReadEntry(string memoryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (!MemoryId.TryParse(memoryId, out var id))
        {
            return null;
        }

        return Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value))
            ? await Brain.Get<IMemoryEntry>(id.Value).Read(ct).ConfigureAwait(true)
            : null;
    }

    public Task<MemoryCatalogHeader[]> ListEntries(string? kind = null, int skip = 0, int take = 100, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.Query(kind, skip, take));
    }

    public async Task<MemoryEntryRecord> SaveEntry(string memoryId, MemoryEntryWrite entry, CancellationToken ct = default)
    {
        RequireSameBrain();
        var id = new MemoryId(memoryId);
        ArgumentNullException.ThrowIfNull(entry);

        var record = await WriteEntryGrainOrSynthesizeAsync(id, entry, ct).ConfigureAwait(true);
        await UpsertCatalogHeadersAsync([MemoryProjectionBuilder.ToHeader(record)]).ConfigureAwait(true);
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
                tasks[i] = WriteEntryGrainOrSynthesizeAsync(new MemoryId(item.MemoryId), item.Entry, ct);
            }

            var completed = await Task.WhenAll(tasks).ConfigureAwait(true);
            Array.Copy(completed, 0, records, offset, sliceLen);
        }

        await UpsertCatalogHeadersAsync([.. records.Select(MemoryProjectionBuilder.ToHeader)]).ConfigureAwait(true);
        // RelateGraphNeuron already checkpoints on a 30s timer and on deactivation (and SqliteImportersNeuron flushes once
        // on job completion), so per-chunk SaveBatch mutations never close/copy/upload the whole .rl file mid-import.
        await ProjectRecordsToIndexesAsync(records, graphEntities, graphLinks, flushGraph: false, ct).ConfigureAwait(true);
        return records.Length;
    }

    public async Task<bool> ForgetEntry(string memoryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (!MemoryId.TryParse(memoryId, out var id))
        {
            return false;
        }

        var forgotten = false;
        if (Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value)))
        {
            forgotten = await Brain.Get<IMemoryEntry>(id.Value).Forget(ct).ConfigureAwait(true);
        }

        var (nextCatalog, removed) = State.RemoveHeader(id);
        if (removed)
        {
            forgotten = true;
            await Store(nextCatalog).ConfigureAwait(true);
        }

        await _index.DeleteByMemoryIdAsync(Id.Brain.Value, id.Value, ct).ConfigureAwait(true);

        using var scope = EnterModuleScope();
        await ResolveGraphPort().DeleteMemoryNodeAsync(id, ct).ConfigureAwait(true);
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
        if (string.IsNullOrWhiteSpace(chunk.Text))
        {
            return;
        }

        var id = new MemoryId($"conv:{conversationId}");
        var speaker = string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();
        var effectiveTitle = string.IsNullOrWhiteSpace(title) ? $"Conversation ({chunk.OccurredAt:yyyy-MM-dd})" : title.Trim();
        var utterance = new MemoryUtterance(chunk.ChunkId, chunk.SpeakerId, speaker, chunk.IsOwner, chunk.Text.Trim(), chunk.OccurredAt);

        var entryWrite = new MemoryEntryWrite(
            Kind: MemoryProjectionBuilder.MapSourceKind(kind),
            Trust: trust,
            Title: effectiveTitle,
            Summary: MemoryProjectionBuilder.ClipSummary($"{speaker}: {chunk.Text.Trim()}"),
            OccurredAt: chunk.OccurredAt,
            ConversationId: conversationId,
            Participants: participants,
            Transcript: [utterance]);

        var record = await WriteEntryGrainOrSynthesizeAsync(id, entryWrite, ct).ConfigureAwait(true);
        await UpsertCatalogHeadersAsync([MemoryProjectionBuilder.ToHeader(record)]).ConfigureAwait(true);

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
            id.Value,
            ct).ConfigureAwait(true);
    }

    public async Task<EpisodeIngestResult> RecordEpisode(MemoryEpisodeInput episode, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episode);
        var id = new MemoryId($"ep:{episode.EpisodeId}");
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
        var summaryPreview = MemoryProjectionBuilder.BuildEpisodePreview(episode.Title, utterances, decisions, actions);
        var entryWrite = new MemoryEntryWrite(
            Kind: MemoryProjectionBuilder.MapSourceKind(episode.Kind),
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

        var savedRecord = await WriteEntryGrainOrSynthesizeAsync(id, entryWrite, ct).ConfigureAwait(true);
        await UpsertCatalogHeadersAsync([MemoryProjectionBuilder.ToHeader(savedRecord)]).ConfigureAwait(true);

        using var scope = EnterModuleScope();
        var result = await _pipeline.RecordEpisodeAsync(Id.Brain.Value, episode, TryGetGraph(), id.Value, ct).ConfigureAwait(true);
        if (result.LearnedOwnerPreferences.Length > 0 && Context.ClassOf(IWorkingMemory.NeuronType) is not null)
        {
            await SyncLearnedPreferencesToWorkingMemoryAsync(result.LearnedOwnerPreferences).ConfigureAwait(true);
        }

        return result;
    }

    public Task<PersonalTurnContext> BuildTurnContext(string query, int limit = 8, CancellationToken ct = default)
        => _pipeline.BuildTurnContextAsync(Id.Brain.Value, query, Context.Time.GetUtcNow(), TryGetGraph(), limit, ct);

    public async Task<string> QueueArchiveImport(
        string attachmentId,
        string? fileName = null,
        string? conversationKey = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        var cleanId = attachmentId.Trim();
        var effectiveName = string.IsNullOrWhiteSpace(fileName) ? $"{cleanId}.sqlite" : fileName.Trim();
        var effectiveConv = string.IsNullOrWhiteSpace(conversationKey) ? "conversations/main" : conversationKey.Trim();

        await Publish(new Attachments.AttachmentStored(cleanId, effectiveName, Attachments.AttachmentValidator.SqliteMediaType, effectiveConv))
            .ConfigureAwait(true);
        return $"Queued SQLite memory import for '{effectiveName}' ({cleanId}). Call ai_personal_memory_list_imports to track live progress.";
    }

    public async Task<WorkSnapshot[]> ListImports(CancellationToken ct = default)
    {
        RequireSameBrain();
        if (Context.ClassOf("ai.work") is null)
        {
            return [];
        }

        using var scope = EnterModuleScope();
        var all = await Brain.Get<IWork>().List(ct).ConfigureAwait(true);
        return [.. all.Where(static w => w.Owner.Contains("memory-import", StringComparison.OrdinalIgnoreCase))];
    }

    public async Task<WorkSnapshot?> CancelImport(string workIdOrAttachmentId, string? reason = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(workIdOrAttachmentId) || Context.ClassOf("ai.work") is null)
        {
            return null;
        }

        var target = workIdOrAttachmentId.Trim();
        using var scope = EnterModuleScope();
        var work = Brain.Get<IWork>();
        var imports = (await work.List(ct).ConfigureAwait(true))
            .Where(static w => w.Owner.Contains("memory-import", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var match = imports.LastOrDefault(w =>
            string.Equals(w.WorkId, target, StringComparison.OrdinalIgnoreCase)
            || string.Equals(w.Key, target, StringComparison.OrdinalIgnoreCase)
            || string.Equals(w.Title, target, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return null;
        }

        return await work.Cancel(match.WorkId, reason ?? "Cancelled via personal memory", ct).ConfigureAwait(true);
    }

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
        if (string.IsNullOrWhiteSpace(nameOrEmail))
        {
            return null;
        }

        var query = nameOrEmail.Trim().TrimStart('@');
        var hitsTask = _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: string.Empty,
            Person: query,
            Limit: 10), ct);

        using var scope = EnterModuleScope();
        var (graphName, graphEmail, graphOrg, openCommitments) = await ResolveGraphPort().QueryPersonAsync(query, ct).ConfigureAwait(true);

        var hits = await hitsTask.ConfigureAwait(true);
        if (hits.Length == 0 && graphName is null && graphEmail is null)
        {
            return null;
        }

        var uniqueMeetings = hits
            .GroupBy(static h => h.MeetingEventRef ?? h.RecordingFileId ?? h.MemoryId ?? h.Title, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g.First())
            .ToArray();

        return new PersonBriefResult(
            Name: graphName ?? nameOrEmail.Trim(),
            Email: graphEmail ?? (nameOrEmail.Contains('@', StringComparison.Ordinal) && nameOrEmail.Contains('.', StringComparison.Ordinal) ? nameOrEmail.Trim() : null),
            Organization: graphOrg,
            SharedMeetingCount: uniqueMeetings.Length,
            RecentMeetings: [.. uniqueMeetings.Take(5).Select(static h => h.Title)],
            OpenCommitments: openCommitments);
    }

    public async Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileId))
        {
            return null;
        }

        var cleanId = fileId.Trim();
        var entryId = new MemoryId(cleanId.StartsWith("plaud:", StringComparison.OrdinalIgnoreCase) ? cleanId : $"plaud:{cleanId}");

        MemoryEntryRecord? authoritative = null;
        if (Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, entryId.Value)))
        {
            authoritative = await Brain.Get<IMemoryEntry>(entryId.Value).Read(ct).ConfigureAwait(true);
        }

        var hitsTask = _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(Query: cleanId, Limit: 5), ct);

        using var scope = EnterModuleScope();
        var (graphTitle, graphSummary, graphDecisions, graphActions) = await ResolveGraphPort().QueryRecordingAsync(cleanId, ct).ConfigureAwait(true);

        var decisions = authoritative is { Decisions.Length: > 0 } ? authoritative.Decisions : graphDecisions;
        var actionItems = authoritative is { ActionItems.Length: > 0 } ? authoritative.ActionItems : graphActions;

        var hits = await hitsTask.ConfigureAwait(true);
        var match = hits.FirstOrDefault(h => string.Equals(h.RecordingFileId, cleanId, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault();
        if (authoritative is null && match is null && graphTitle is null)
        {
            return null;
        }

        return new RecordingReadResult(
            FileId: cleanId,
            Title: authoritative?.Title ?? graphTitle ?? match?.Title ?? cleanId,
            Summary: authoritative?.Summary ?? graphSummary ?? match?.Snippet ?? string.Empty,
            Decisions: decisions,
            ActionItems: actionItems,
            ChapterTranscript: MemoryProjectionBuilder.FormatRecordingChapter(authoritative, chapterIndex));
    }

    private async Task<MemoryEntryRecord> WriteEntryGrainOrSynthesizeAsync(
        MemoryId id,
        MemoryEntryWrite entry,
        CancellationToken ct)
    {
        if (Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value)))
        {
            return await Brain.Get<IMemoryEntry>(id.Value).Record(entry, ct).ConfigureAwait(true);
        }

        return MemoryEntryNeuronState.SynthesizeRecord(id, existing: null, entry, Context.Time.GetUtcNow());
    }

    private async Task UpsertCatalogHeadersAsync(IReadOnlyList<MemoryCatalogHeader> incoming)
    {
        var next = State.UpsertHeaders(incoming);
        if (!ReferenceEquals(next, State))
        {
            await Store(next).ConfigureAwait(true);
        }
    }

    private async Task ProjectRecordsToIndexesAsync(
        IReadOnlyList<MemoryEntryRecord> records,
        MemoryEntity[]? graphEntities,
        MemoryLink[]? graphLinks,
        bool flushGraph,
        CancellationToken ct)
    {
        var (summaryDocs, chunkDocs) = MemoryProjectionBuilder.BuildVectorDocuments(records);
        if (summaryDocs.Count > 0)
        {
            await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.EpisodicSummariesCollection, summaryDocs, ct).ConfigureAwait(true);
        }

        foreach (var chunkBatch in chunkDocs.Chunk(128))
        {
            await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.TranscriptChunksCollection, chunkBatch, ct).ConfigureAwait(true);
        }

        using var scope = EnterModuleScope();
        await ResolveGraphPort().ProjectRecordsAsync(records, graphEntities, graphLinks, flushGraph, ct).ConfigureAwait(true);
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
#pragma warning disable CA1031
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Warn_WorkingMemory_preference_sync_skippe(_logger, ex);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "WorkingMemory preference sync skipped.")]
    private static partial void Warn_WorkingMemory_preference_sync_skippe(ILogger logger, Exception exception);
}
