using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;

namespace IntoChat.OS.Host.Storage;

internal sealed record PersistedSlabMetadataEntry(
    string EntryId,
    string Collection,
    string Kind,
    string Title,
    string Text,
    int VectorOffset,
    int VectorLength,
    long OccurredAtUnixMs,
    long? InhibitedAtUnixMs,
    Dictionary<string, string>? Metadata);

internal sealed record PersistedVectorWalDelta(
    bool IsInhibition,
    string Collection,
    string EntryId,
    string Kind,
    string Title,
    string Text,
    float[]? Vector,
    long OccurredAtUnixMs,
    long? InhibitedAtUnixMs,
    Dictionary<string, string>? Metadata);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<PersistedSlabMetadataEntry>))]
[JsonSerializable(typeof(PersistedVectorWalDelta))]
internal sealed partial class SlabVectorJsonContext : JsonSerializerContext;

internal sealed partial class BrainSlabArena(string brainId)
{
    private const uint SlabMagic = 0x42414C53;
    private const string SealAccount = "sovereign-vectors";
    private const string SealContextPrefix = "IntoChatOS.VectorSlab.v1:";
    private const string WalSealContextPrefix = "IntoChatOS.VectorWal.v1:";
    private const int WalCompactionThreshold = 256;

    private readonly Dictionary<string, int> _indexByKey = new(StringComparer.Ordinal);
    private readonly List<PersistedSlabMetadataEntry> _entries = [];
    private float[] _slab = new float[1024];
    private int _slabUsed;
    private int _walFramesSinceCompact;
    private bool _loaded;

    public SemaphoreSlim Gate { get; } = new(1, 1);

    public void EnsureLoaded(SovereignHome home, IMasterKeyCustody? custody)
    {
        if (_loaded) { return; }
        _loaded = true;
        if (home.IsInMemory) { return; }
        var path = home.BrainVectorSlabPath(brainId);
        if (File.Exists(path)) { LoadBaseSlabFile(path, custody); }
        var walPath = home.BrainVectorWalPath(brainId);
        if (File.Exists(walPath)) { ReplayWalFile(walPath, custody); }
    }

    public void UpsertBatch(string collection, IReadOnlyList<VectorCompassEntry> batch)
    {
        foreach (var item in batch)
        {
            var vec = item.Vector ?? [];
            var key = ComposeKey(collection, item.EntryId);
            var dict = item.Metadata is null ? null : new Dictionary<string, string>(item.Metadata, StringComparer.Ordinal);
            if (_indexByKey.TryGetValue(key, out var existingIdx))
            {
                var prev = _entries[existingIdx];
                var offset = prev.VectorLength == vec.Length ? CopyInPlace(vec, prev.VectorOffset) : AppendVectorToSlab(vec);
                _entries[existingIdx] = new PersistedSlabMetadataEntry(item.EntryId, collection, item.Kind, item.Title, item.Text, offset, vec.Length, item.OccurredAtUnixMs, InhibitedAtUnixMs: null, dict);
            }
            else
            {
                var offset = AppendVectorToSlab(vec);
                _indexByKey[key] = _entries.Count;
                _entries.Add(new PersistedSlabMetadataEntry(item.EntryId, collection, item.Kind, item.Title, item.Text, offset, vec.Length, item.OccurredAtUnixMs, InhibitedAtUnixMs: null, dict));
            }
        }
    }

    public bool Inhibit(string entryId, long inhibitedAtUnixMs, string? collection = null)
    {
        var changed = false;
        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (!string.IsNullOrWhiteSpace(collection) && !string.Equals(e.Collection, collection, StringComparison.Ordinal)) { continue; }
            if (MatchesEntryOrMemoryId(e, entryId)) { _entries[i] = e with { InhibitedAtUnixMs = inhibitedAtUnixMs }; changed = true; }
        }
        return changed;
    }

    public IReadOnlyList<VectorCompassHit> Search(
        string? collection, ReadOnlySpan<float> queryVector, string? lexicalQuery, VectorCompassFilter? filter, int topK)
    {
        if (_entries.Count == 0) { return []; }
        var queryTokens = VectorSimilarityHelpers.TokenizeBilingual(lexicalQuery);
        var scored = CollectCandidates(collection, queryVector, queryTokens, filter);
        if (scored.Count == 0) { return []; }
        if (queryVector.IsEmpty && queryTokens.Count == 0)
        {
            return [.. scored.Select(static s => ToHit(s.Entry, 1.0)).OrderByDescending(static h => h.OccurredAtUnixMs).Take(topK)];
        }
        return [.. ReciprocalRankFusion.Fuse(scored)
            .Select(static x => ToHit(x.Item, Math.Min(1.0, x.Score)))
            .OrderByDescending(static h => h.Score)
            .ThenByDescending(static h => h.OccurredAtUnixMs)
            .Take(topK)];
    }

    private List<(PersistedSlabMetadataEntry Entry, double Dense, double Lexical)> CollectCandidates(
        string? collection, ReadOnlySpan<float> queryVector, HashSet<string> queryTokens, VectorCompassFilter? filter)
    {
        var scored = new List<(PersistedSlabMetadataEntry Entry, double Dense, double Lexical)>(_entries.Count);
        foreach (var e in _entries)
        {
            if (!IsEligibleEntry(e, collection, filter)) { continue; }
            var dense = (!queryVector.IsEmpty && e.VectorLength > 0)
                ? VectorSimilarityHelpers.PositiveCosineSimilarity(queryVector, _slab.AsSpan(e.VectorOffset, e.VectorLength)) : 0.0;
            var lexical = queryTokens.Count > 0 && (dense > 0.14 || queryVector.IsEmpty || _entries.Count <= 2048 || VectorSimilarityHelpers.HasTitleOverlap(queryTokens, e.Title))
                ? VectorSimilarityHelpers.ScoreLexicalOverlap(queryTokens, e.Title, e.Text, emptyQueryScore: 0.0) : 0.0;
            if (dense > 0.02 || lexical > 0 || (queryVector.IsEmpty && queryTokens.Count == 0)) { scored.Add((e, dense, lexical)); }
        }
        return scored;
    }

    private static bool IsEligibleEntry(PersistedSlabMetadataEntry e, string? collection, VectorCompassFilter? filter)
        => e.InhibitedAtUnixMs is null
            && (string.IsNullOrWhiteSpace(collection) || string.Equals(e.Collection, collection, StringComparison.Ordinal))
            && MatchesFilter(e, filter);

    private int CopyInPlace(float[] vec, int offset) { if (vec.Length > 0) { vec.CopyTo(_slab.AsSpan(offset, vec.Length)); } return offset; }

    private int AppendVectorToSlab(float[] vec)
    {
        if (vec.Length == 0) { return _slabUsed; }
        if (_slabUsed + vec.Length > _slab.Length) { Array.Resize(ref _slab, Math.Max(_slab.Length * 2, _slabUsed + vec.Length)); }
        var offset = _slabUsed;
        vec.CopyTo(_slab.AsSpan(offset, vec.Length));
        _slabUsed += vec.Length;
        return offset;
    }

    private static bool MatchesEntryOrMemoryId(PersistedSlabMetadataEntry e, string entryId)
        => string.Equals(e.EntryId, entryId, StringComparison.Ordinal)
            || (e.Metadata is not null && e.Metadata.TryGetValue("memoryId", out var mid) && string.Equals(mid, entryId, StringComparison.Ordinal));

    private static VectorCompassHit ToHit(PersistedSlabMetadataEntry e, double score)
        => new(e.EntryId, e.Collection, e.Kind, e.Title, e.Text, score, e.OccurredAtUnixMs, e.Metadata);

    private static string ComposeKey(string collection, string entryId) => $"{collection}\u001f{entryId}";

    private static bool MatchesFilter(PersistedSlabMetadataEntry e, VectorCompassFilter? filter)
    {
        if (filter is null) { return true; }
        if (!string.IsNullOrWhiteSpace(filter.Kind) && !string.Equals(e.Kind, filter.Kind, StringComparison.OrdinalIgnoreCase)) { return false; }
        if ((filter.FromUnixMs is { } from && e.OccurredAtUnixMs < from) || (filter.ToUnixMs is { } to && e.OccurredAtUnixMs > to)) { return false; }
        return MatchesTagFilter(e, filter.RequiredTagKey, filter.RequiredTagValue);
    }

    private static bool MatchesTagFilter(PersistedSlabMetadataEntry e, string? key, string? expectedValue)
    {
        if (string.IsNullOrWhiteSpace(key)) { return true; }
        if (e.Metadata is null || !e.Metadata.TryGetValue(key, out var val)) { return false; }
        if (expectedValue is null) { return true; }
        return string.Equals(key, "participants", StringComparison.OrdinalIgnoreCase)
            ? val.Contains(expectedValue, StringComparison.OrdinalIgnoreCase)
            : string.Equals(val, expectedValue, StringComparison.OrdinalIgnoreCase);
    }
}
