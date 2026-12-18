using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Thin coordinator neuron (<c>ai.personal-memory</c>) delegating catalog domain rules to <see cref="PersonalMemoryCatalogState"/>,
/// projection shaping to <see cref="PersonalMemoryHelpers"/>, and graph persistence to <see cref="IBrainGraphStore"/>.
/// </summary>
[Neuron("ai.personal-memory", State = "personal-memory-catalog")]
internal sealed partial class PersonalMemoryNeuron : Neuron<PersonalMemoryCatalogState>, IPersonalMemory
{
    private const int BatchConcurrency = 32;
    private readonly IVectorMemoryIndex _index;
    private readonly IBrainGraphStore? _graphStore;
    private readonly EpisodeMemoryPipeline _pipeline;
    private readonly EdgeAuthority? _edgeAuthority;
    private readonly ILogger _logger;

    public PersonalMemoryNeuron(
        IVectorMemoryIndex? index = null,
        EdgeAuthority? edgeAuthority = null,
        IBrainGraphStore? graphStore = null,
        IOsKnowledgeIngestor? ingestor = null,
        ILogger<PersonalMemoryNeuron>? logger = null,
        ILoggerFactory? loggerFactory = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<PersonalMemoryNeuron>.Instance;
        _index = index ?? new LocalHybridVectorMemoryIndex(logger: loggerFactory?.CreateLogger<LocalHybridVectorMemoryIndex>());
        _graphStore = graphStore;
        _pipeline = new EpisodeMemoryPipeline(_index, (ILogger?)loggerFactory?.CreateLogger<EpisodeMemoryPipeline>() ?? _logger, ingestor);
        _edgeAuthority = edgeAuthority;
    }

    private IDisposable? EnterModuleScope()
        => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    private IMemoryGraphPort ResolveGraphPort()
        => _graphStore is not null ? new BrainGraphStoreMemoryPort(_graphStore, Id.Brain, _logger) : IMemoryGraphPort.NoOp;

    public Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default)
        => _index.SearchAsync(Id.Brain.Value, request, ct);

    public async Task<MemoryEntryRecord?> ReadEntry(string memoryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return MemoryId.TryParse(memoryId, out var id) && Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value))
            ? await Brain.Get<IMemoryEntry>(id.Value).Read(ct)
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
        ArgumentNullException.ThrowIfNull(entry);
        var record = await WriteEntryGrainOrSynthesizeAsync(new MemoryId(memoryId), entry, ct);
        await UpsertCatalogHeadersAsync([MemoryProjectionBuilder.ToHeader(record)]);
        await ProjectRecordsToIndexesAsync([record], null, null, false, ct);
        return record;
    }

    public async Task<int> SaveBatch(MemoryBatchItem[] entries, MemoryEntity[]? graphEntities = null, MemoryLink[]? graphLinks = null, CancellationToken ct = default)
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
                tasks[i] = WriteEntryGrainOrSynthesizeAsync(new MemoryId(entries[offset + i].MemoryId), entries[offset + i].Entry, ct);
            }

            Array.Copy(await Task.WhenAll(tasks), 0, records, offset, sliceLen);
        }

        await UpsertCatalogHeadersAsync([.. records.Select(MemoryProjectionBuilder.ToHeader)]);
        await ProjectRecordsToIndexesAsync(records, graphEntities, graphLinks, false, ct);
        return records.Length;
    }

    public async Task<bool> ForgetEntry(string memoryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (!MemoryId.TryParse(memoryId, out var id))
        {
            return false;
        }

        var forgotten = Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value))
            && await Brain.Get<IMemoryEntry>(id.Value).Forget(ct);
        var (nextCatalog, removed) = State.RemoveHeader(id);
        if (removed)
        {
            forgotten = true;
            await Store(nextCatalog);
        }

        await _index.DeleteByMemoryIdAsync(Id.Brain.Value, id.Value, ct);
        using var scope = EnterModuleScope();
        await ResolveGraphPort().DeleteMemoryNodeAsync(id, ct);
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
                if (await Brain.Get<IMemoryEntry>(header.MemoryId).Read(ct) is { Deleted: false } rec)
                {
                    records.Add(rec);
                }
            }

            if (records.Count > 0)
            {
                await ProjectRecordsToIndexesAsync(records, null, null, true, ct);
                rebuilt += records.Count;
            }
        }

        return rebuilt;
    }

    public async Task RecordTurnChunk(string conversationId, MemorySourceKind kind, MemoryTrustLevel trust, string title, MemoryTurnChunkInput chunk, string[]? participants = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (string.IsNullOrWhiteSpace(chunk.Text)) { return; }
        var (id, effectiveTitle, entryWrite) = PersonalMemoryHelpers.BuildTurnChunkWrite(conversationId, kind, trust, title, chunk, participants);
        var record = await WriteEntryGrainOrSynthesizeAsync(id, entryWrite, ct);
        await UpsertCatalogHeadersAsync([MemoryProjectionBuilder.ToHeader(record)]);
        using var scope = EnterModuleScope();
        await _pipeline.RecordInstantTurnChunkAsync(Id.Brain.Value, conversationId, kind, trust, effectiveTitle, chunk, participants, null, id.Value, ct);
    }

    public async Task<EpisodeIngestResult> RecordEpisode(MemoryEpisodeInput episode, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episode);
        var (id, entryWrite) = PersonalMemoryHelpers.BuildEpisodeWrite(episode);
        var savedRecord = await WriteEntryGrainOrSynthesizeAsync(id, entryWrite, ct);
        await UpsertCatalogHeadersAsync([MemoryProjectionBuilder.ToHeader(savedRecord)]);
        using var scope = EnterModuleScope();
        var result = await _pipeline.RecordEpisodeAsync(Id.Brain.Value, episode, null, id.Value, ct);
        if (result.LearnedOwnerPreferences.Length > 0 && Context.ClassOf(IWorkingMemory.NeuronType) is not null)
        {
            await SyncLearnedPreferencesAsync(result.LearnedOwnerPreferences);
        }

        return result;
    }

    public Task<PersonalTurnContext> BuildTurnContext(string query, int limit = 8, CancellationToken ct = default)
        => _pipeline.BuildTurnContextAsync(Id.Brain.Value, query, Context.Time.GetUtcNow(), null, limit, ct);

    public async Task<string> QueueArchiveImport(string attachmentId, string? fileName = null, string? conversationKey = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        var cleanId = attachmentId.Trim();
        var effectiveName = string.IsNullOrWhiteSpace(fileName) ? $"{cleanId}.sqlite" : fileName.Trim();
        var effectiveConv = string.IsNullOrWhiteSpace(conversationKey) ? "conversations/main" : conversationKey.Trim();
        await Publish(new Attachments.AttachmentStored(cleanId, effectiveName, Attachments.AttachmentValidator.SqliteMediaType, effectiveConv));
        return $"Queued SQLite memory import for '{effectiveName}' ({cleanId}). Call ai_personal_memory_list_imports to track live progress.";
    }

    public async Task<WorkSnapshot[]> ListImports(CancellationToken ct = default)
    {
        RequireSameBrain();
        if (Context.ClassOf("ai.work") is null) { return []; }
        using var scope = EnterModuleScope();
        return [.. (await Brain.Get<IWork>().List(ct)).Where(static w => w.Owner.Contains("memory-import", StringComparison.OrdinalIgnoreCase))];
    }

    public async Task<WorkSnapshot?> CancelImport(string workIdOrAttachmentId, string? reason = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(workIdOrAttachmentId) || Context.ClassOf("ai.work") is null) { return null; }
        var target = workIdOrAttachmentId.Trim();
        using var scope = EnterModuleScope();
        var work = Brain.Get<IWork>();
        var match = (await work.List(ct))
            .Where(static w => w.Owner.Contains("memory-import", StringComparison.OrdinalIgnoreCase))
            .LastOrDefault(w => string.Equals(w.WorkId, target, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.Key, target, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.Title, target, StringComparison.OrdinalIgnoreCase));
        return match is null ? null : await work.Cancel(match.WorkId, reason ?? "Cancelled via personal memory", ct);
    }
    public async Task<int> Index(MemoryCollection collection, MemoryDocument[] documents, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Length is 0 or > 256) { throw new ArgumentOutOfRangeException(nameof(documents), "Index 1-256 documents per call."); }
        if (collection == MemoryCollection.Summaries) { return await SaveBatch(PersonalMemoryHelpers.BuildSummaryBatch(documents), ct: ct); }
        await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.TranscriptChunksCollection, PersonalMemoryHelpers.BuildChunkVectorDocs(documents), ct);
        return documents.Length;
    }
    public async Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nameOrEmail)) { return null; }
        var query = nameOrEmail.Trim().TrimStart('@');
        var hitsTask = _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(Query: string.Empty, Person: query, Limit: 10), ct);
        using var scope = EnterModuleScope();
        var (graphName, graphEmail, graphOrg, openCommitments) = await ResolveGraphPort().QueryPersonAsync(query, ct);
        return PersonalMemoryHelpers.BuildPersonBrief(nameOrEmail, await hitsTask, graphName, graphEmail, graphOrg, openCommitments);
    }
    public async Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileId)) { return null; }
        var cleanId = fileId.Trim();
        var entryId = new MemoryId(cleanId.StartsWith("plaud:", StringComparison.OrdinalIgnoreCase) ? cleanId : $"plaud:{cleanId}");
        var authoritative = Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, entryId.Value)) ? await Brain.Get<IMemoryEntry>(entryId.Value).Read(ct) : null;
        var hitsTask = _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(Query: cleanId, Limit: 5), ct);
        using var scope = EnterModuleScope();
        var (graphTitle, graphSummary, graphDecisions, graphActions) = await ResolveGraphPort().QueryRecordingAsync(cleanId, ct);
        var hits = await hitsTask;
        var match = hits.FirstOrDefault(h => string.Equals(h.RecordingFileId, cleanId, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault();
        if (authoritative is null && match is null && graphTitle is null) { return null; }
        return new RecordingReadResult(
            cleanId, authoritative?.Title ?? graphTitle ?? match?.Title ?? cleanId, authoritative?.Summary ?? graphSummary ?? match?.Snippet ?? string.Empty,
            authoritative is { Decisions.Length: > 0 } ? authoritative.Decisions : graphDecisions,
            authoritative is { ActionItems.Length: > 0 } ? authoritative.ActionItems : graphActions,
            MemoryProjectionBuilder.FormatRecordingChapter(authoritative, chapterIndex));
    }
    private Task<MemoryEntryRecord> WriteEntryGrainOrSynthesizeAsync(MemoryId id, MemoryEntryWrite entry, CancellationToken ct)
        => Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value))
            ? Brain.Get<IMemoryEntry>(id.Value).Record(entry, ct)
            : Task.FromResult(MemoryEntryNeuronState.SynthesizeRecord(id, null, entry, Context.Time.GetUtcNow()));
    private async Task UpsertCatalogHeadersAsync(IReadOnlyList<MemoryCatalogHeader> incoming)
    {
        var next = State.UpsertHeaders(incoming);
        if (!ReferenceEquals(next, State)) { await Store(next); }
    }
    private async Task ProjectRecordsToIndexesAsync(IReadOnlyList<MemoryEntryRecord> records, MemoryEntity[]? graphEntities, MemoryLink[]? graphLinks, bool flushGraph, CancellationToken ct)
    {
        var (summaryDocs, chunkDocs) = MemoryProjectionBuilder.BuildVectorDocuments(records);
        if (summaryDocs.Count > 0) { await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.EpisodicSummariesCollection, summaryDocs, ct); }
        foreach (var chunkBatch in chunkDocs.Chunk(128)) { await _index.UpsertBatchAsync(Id.Brain, IVectorMemoryIndex.TranscriptChunksCollection, chunkBatch, ct); }
        using var scope = EnterModuleScope();
        await ResolveGraphPort().ProjectRecordsAsync(records, graphEntities, graphLinks, flushGraph, ct);
    }
    private async Task SyncLearnedPreferencesAsync(string[] learnedPreferences)
    {
        try
        {
            var wm = Brain.Get<IWorkingMemory>(IWorkingMemory.DefaultKey);
            var existing = await wm.GetSlice(WorkingMemorySliceKind.User);
            if (PersonalMemoryHelpers.MergeLearnedPreferences(existing?.Content, learnedPreferences, WorkingMemoryNeuron.MaxUserCharacters) is { } joined)
            {
                await wm.SetSlice(WorkingMemorySliceKind.User, joined);
            }
        }
#pragma warning disable CA1031
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Warn_WorkingMemory_preference_sync_skippe(_logger, ex);
        }
    }
    [LoggerMessage(Level = LogLevel.Warning, Message = "WorkingMemory preference sync skipped.")]
    private static partial void Warn_WorkingMemory_preference_sync_skippe(ILogger logger, Exception exception);
}
