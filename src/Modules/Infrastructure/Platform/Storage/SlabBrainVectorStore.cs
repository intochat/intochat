using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Host.Storage;

public sealed class SlabBrainVectorStore : IBrainVectorStore, ICompactableVectorStore
{
    public const double DenseWeight = ReciprocalRankFusion.DenseWeight;
    public const double LexicalWeight = ReciprocalRankFusion.LexicalWeight;
    public const double MinHybridScore = ReciprocalRankFusion.MinHybridScore;
    public const int RrfK = ReciprocalRankFusion.RrfK;

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ProcrustesCompassAligner? _aligner;
    private readonly int _warmTierThreshold;
    private readonly ConcurrentDictionary<string, BrainSlabArena> _arenas = new(StringComparer.Ordinal);

    public SlabBrainVectorStore(
        SovereignHome home,
        IMasterKeyCustody? custody = null,
        ProcrustesCompassAligner? aligner = null,
        int warmTierThreshold = BrainSlabArena.DefaultWarmTierThreshold)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
        _aligner = aligner;
        _warmTierThreshold = Math.Max(1, warmTierThreshold);
    }

    public SovereignHome Home => _home;

    public float[] AlignVector(float[] vector, string? modelId = null)
        => _aligner is null || vector.Length == 0 || vector.Length == _aligner.TargetDimensions
            ? vector
            : _aligner.Project(modelId, vector);

    public static IReadOnlyList<(T Item, double Score)> FuseByReciprocalRank<T>(
        IReadOnlyList<(T Item, double Dense, double Lexical)> candidates)
        => ReciprocalRankFusion.Fuse(candidates);

    public async ValueTask UpsertBatchAsync(
        BrainId brain,
        string collection,
        IReadOnlyList<VectorCompassEntry> entries,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(entries);
        ct.ThrowIfCancellationRequested();
        if (entries.Count == 0)
        {
            return;
        }

        var aligned = AlignBatch(entries);
        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.EnsureLoaded(_home, _custody);
            arena.UpsertBatch(collection, aligned);
            await arena.AppendWalOrCompactAsync(_home, _custody, BuildUpsertDeltas(collection, aligned), ct).ConfigureAwait(false);
        }
        finally
        {
            _ = arena.Gate.Release();
        }
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? lexicalQuery,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (topK <= 0) { return []; }
        var alignedQuery = (_aligner is not null && !queryVector.IsEmpty && queryVector.Length != _aligner.TargetDimensions)
            ? _aligner.Project(modelId: null, queryVector.ToArray()).AsMemory()
            : queryVector;
        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try { arena.EnsureLoaded(_home, _custody); return arena.Search(_home, collection, alignedQuery.Span, lexicalQuery, filter, topK); }
        finally { _ = arena.Gate.Release(); }
    }

    public ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default)
        => InhibitEntryInternalAsync(brain, collection: null, entryId, inhibitedAtUnixMs, ct);

    public ValueTask InhibitEntryAsync(BrainId brain, string collection, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default)
        => InhibitEntryInternalAsync(brain, collection, entryId, inhibitedAtUnixMs, ct);

    public async ValueTask CompactSlabAsync(BrainId brain, CancellationToken ct = default)
    {
        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.EnsureLoaded(_home, _custody);
            await arena.CompactAndPersistFullSlabAsync(_home, _custody, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = arena.Gate.Release();
        }
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SampleCounterfactualFoilsAsync(
        BrainId brain,
        ReadOnlyMemory<float> centroid,
        IReadOnlySet<string> excludedEntryIds,
        int maxFoils = 32,
        CancellationToken ct = default)
    {
        var hits = await SearchTopKAsync(brain, collection: null, centroid, lexicalQuery: null, filter: null, topK: maxFoils + excludedEntryIds.Count + 8, ct).ConfigureAwait(false);
        return [.. hits.Where(h => !excludedEntryIds.Contains(h.EntryId)).Take(maxFoils)];
    }

    private async ValueTask InhibitEntryInternalAsync(
        BrainId brain,
        string? collection,
        string entryId,
        long inhibitedAtUnixMs,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ct.ThrowIfCancellationRequested();

        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.EnsureLoaded(_home, _custody);
            if (arena.Inhibit(entryId, inhibitedAtUnixMs, collection))
            {
                PersistedVectorWalDelta[] delta =
                [
                    new(true, collection ?? string.Empty, entryId, string.Empty, string.Empty, string.Empty, null, 0, inhibitedAtUnixMs, null),
                ];
                await arena.AppendWalOrCompactAsync(_home, _custody, delta, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = arena.Gate.Release();
        }
    }

    private IReadOnlyList<VectorCompassEntry> AlignBatch(IReadOnlyList<VectorCompassEntry> entries)
        => _aligner is null
            ? entries
            : [.. entries.Select(e => e.Vector is { Length: > 0 } v && v.Length != _aligner.TargetDimensions ? e with { Vector = _aligner.Project(modelId: null, v) } : e)];

    private static PersistedVectorWalDelta[] BuildUpsertDeltas(string collection, IReadOnlyList<VectorCompassEntry> alignedEntries)
        => [.. alignedEntries.Select(e => new PersistedVectorWalDelta(
            false,
            collection,
            e.EntryId,
            e.Kind,
            e.Title,
            e.Text,
            e.Vector,
            e.OccurredAtUnixMs,
            null,
            e.Metadata is null ? null : new Dictionary<string, string>(e.Metadata, StringComparer.Ordinal)))];

    internal int GetQuantizedEntryCount(BrainId brain) => GetArena(brain).QuantizedEntryCount;

    internal int GetWalFramesSinceRotation(BrainId brain) => GetArena(brain).WalFramesSinceRotation;

    private BrainSlabArena GetArena(BrainId brain)
        => _arenas.GetOrAdd(
            string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value,
            id => new BrainSlabArena(id, _warmTierThreshold));
}
