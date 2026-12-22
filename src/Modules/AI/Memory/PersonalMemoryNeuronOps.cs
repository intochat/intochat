using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI;

internal sealed partial class PersonalMemoryNeuron
{
    private IDisposable? EnterModuleScope() => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    private IMemoryGraphPort ResolveGraphPort() => _graphStore is not null ? new BrainGraphStoreMemoryPort(_graphStore, Id.Brain, _logger) : IMemoryGraphPort.NoOp;

    private IRelateGraph? ResolveRelateGraph() => Context.ClassOf(IRelateGraph.TypeName) is not null ? Brain.Get<IRelateGraph>() : null;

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
        if (ResolveRelateGraph() is { } relate && ((graphEntities is { Length: > 0 }) || (graphLinks is { Length: > 0 })))
        {
            _ = await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(relate, graphEntities ?? [], graphLinks ?? [], ct);
        }
    }

    private async Task<PersonalMemoryHit[]> HydrateSearchHitsAsync(PersonalMemoryHit[] hits, CancellationToken ct)
    {
        if (hits.Length == 0) { return hits; }
        var hydrated = new PersonalMemoryHit[hits.Length];
        for (var i = 0; i < hits.Length; i++)
        {
            hydrated[i] = await HydrateSingleHitAsync(hits[i], ct);
        }

        return hydrated;
    }

    private async Task<PersonalMemoryHit> HydrateSingleHitAsync(PersonalMemoryHit hit, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(hit.Snippet) && !string.IsNullOrWhiteSpace(hit.Title)) { return hit; }
        if (string.IsNullOrWhiteSpace(hit.MemoryId)) { return hit; }

        var header = State.Entries.FirstOrDefault(e => string.Equals(e.MemoryId, hit.MemoryId, StringComparison.OrdinalIgnoreCase));
        if (header is not null)
        {
            return hit with
            {
                Title = string.IsNullOrWhiteSpace(hit.Title) ? header.Title : hit.Title,
                Snippet = string.IsNullOrWhiteSpace(hit.Snippet) ? header.Summary : hit.Snippet,
            };
        }

        var entry = MemoryId.TryParse(hit.MemoryId, out var id) && Implements<IMemoryEntry>(IMemoryEntry.IdOf(Id.Brain, id.Value))
            ? await Brain.Get<IMemoryEntry>(id.Value).Read(ct)
            : null;
        return entry is null
            ? hit
            : hit with
            {
                Title = string.IsNullOrWhiteSpace(hit.Title) ? entry.Title : hit.Title,
                Snippet = string.IsNullOrWhiteSpace(hit.Snippet) ? entry.Summary : hit.Snippet,
            };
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_WorkingMemory_preference_sync_skippe(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "WorkingMemory preference sync skipped.")]
    private static partial void Warn_WorkingMemory_preference_sync_skippe(ILogger logger, Exception exception);
}
