using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Host.Custody;
using IntoChat.Host.Strategies;
using IntoChat.State;

namespace IntoChat.Host.Storage;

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

internal readonly record struct WarmQuantSlot(bool IsQuantized, int Offset, int Length, float Scale);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<PersistedSlabMetadataEntry>))]
[JsonSerializable(typeof(PersistedVectorWalDelta))]
internal sealed partial class SlabVectorJsonContext : JsonSerializerContext;

internal sealed partial class BrainSlabArena(string brainId, int warmTierThreshold = BrainSlabArena.DefaultWarmTierThreshold)
{
    public const int DefaultWarmTierThreshold = 25_000;
    private const uint SlabMagic = 0x42414C53;
    private const string SealAccount = "sovereign-vectors";
    private const string SealContextPrefix = "IntoChatOS.VectorSlab.v1:";
    private const string WalSealContextPrefix = "IntoChatOS.VectorWal.v1:";
    private const int WalRotationThreshold = 256;
    private const int MaxRotatedWalSegmentsBeforeCompact = 16;

    private readonly Dictionary<string, int> _indexByKey = new(StringComparer.Ordinal);
    private readonly List<PersistedSlabMetadataEntry> _entries = [];
    private readonly List<WarmQuantSlot> _warmSlots = [];
    private float[] _slab = new float[1024];
    private sbyte[] _warmQuantSlab = [];
    private int _slabUsed;
    private int _warmQuantUsed;
    private int _walFramesSinceCompact;
    private bool _loaded;
    private bool _ftsAvailable;

    public SemaphoreSlim Gate { get; } = new(1, 1);
    public int EntryCount => _entries.Count;
    public int QuantizedEntryCount => _warmSlots.Count(static s => s.IsQuantized);
    public int WalFramesSinceRotation => _walFramesSinceCompact;

    public void EnsureLoaded(SovereignHome home, IMasterKeyCustody? custody)
    {
        if (_loaded) { return; }
        _loaded = true;
        if (home.IsInMemory) { return; }
        EnsureFtsTable(home);
        var path = home.BrainVectorSlabPath(brainId);
        if (File.Exists(path)) { LoadBaseSlabFile(path, custody); }
        foreach (var rotatedWal in EnumerateRotatedWalPaths(home)) { ReplayWalFile(rotatedWal, custody, countActiveWalFrames: false); }
        var walPath = home.BrainVectorWalPath(brainId);
        if (File.Exists(walPath)) { ReplayWalFile(walPath, custody, countActiveWalFrames: true); }
    }

    public void UpsertBatch(string collection, IReadOnlyList<VectorCompassEntry> batch)
    {
        _ftsAvailable = true;
        foreach (var item in batch)
        {
            var vec = item.Vector ?? [];
            var key = ComposeKey(collection, item.EntryId);
            var dict = item.Metadata is null ? null : new Dictionary<string, string>(item.Metadata, StringComparer.Ordinal);
            if (_indexByKey.TryGetValue(key, out var existingIdx)) { UpdateExistingEntry(existingIdx, collection, item, vec, dict); }
            else { AppendNewEntry(key, collection, item, vec, dict); }
            IndexFtsDocument(collection, item.EntryId, item.Title, item.Text);
        }
    }

    private void UpdateExistingEntry(
        int existingIdx, string collection, VectorCompassEntry item, float[] vec, Dictionary<string, string>? dict)
    {
        var prev = _entries[existingIdx];
        if (existingIdx >= warmTierThreshold && vec.Length > 0)
        {
            _warmSlots[existingIdx] = AppendQuantizedVector(vec);
            _entries[existingIdx] = new PersistedSlabMetadataEntry(item.EntryId, collection, item.Kind, item.Title, item.Text, 0, vec.Length, item.OccurredAtUnixMs, null, dict);
            return;
        }

        var offset = prev.VectorLength == vec.Length && !_warmSlots[existingIdx].IsQuantized ? CopyInPlace(vec, prev.VectorOffset) : AppendVectorToSlab(vec);
        _warmSlots[existingIdx] = default;
        _entries[existingIdx] = new PersistedSlabMetadataEntry(item.EntryId, collection, item.Kind, item.Title, item.Text, offset, vec.Length, item.OccurredAtUnixMs, null, dict);
    }

    private void AppendNewEntry(
        string key, string collection, VectorCompassEntry item, float[] vec, Dictionary<string, string>? dict)
    {
        var idx = _entries.Count;
        _indexByKey[key] = idx;
        if (idx >= warmTierThreshold && vec.Length > 0)
        {
            _warmSlots.Add(AppendQuantizedVector(vec));
            _entries.Add(new PersistedSlabMetadataEntry(item.EntryId, collection, item.Kind, item.Title, item.Text, 0, vec.Length, item.OccurredAtUnixMs, null, dict));
            return;
        }

        _warmSlots.Add(default);
        _entries.Add(new PersistedSlabMetadataEntry(item.EntryId, collection, item.Kind, item.Title, item.Text, AppendVectorToSlab(vec), vec.Length, item.OccurredAtUnixMs, null, dict));
    }

    public bool Inhibit(string entryId, long inhibitedAtUnixMs, string? collection = null)
    {
        var changed = false;
        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (!string.IsNullOrWhiteSpace(collection) && !string.Equals(e.Collection, collection, StringComparison.Ordinal)) { continue; }
            if (MatchesEntryOrMemoryId(e, entryId))
            {
                _entries[i] = e with { InhibitedAtUnixMs = inhibitedAtUnixMs };
                RemoveFtsDoc(ComposeKey(e.Collection, e.EntryId));
                changed = true;
            }
        }

        return changed;
    }

    public IReadOnlyList<VectorCompassHit> Search(
        SovereignHome home, string? collection, ReadOnlySpan<float> queryVector, string? lexicalQuery, VectorCompassFilter? filter, int topK)
    {
        if (_entries.Count == 0) { return []; }
        var queryTokens = VectorSimilarityHelpers.TokenizeBilingual(lexicalQuery);
        var ftsScores = queryTokens.Count > 0 ? QueryFtsScores(home, collection, queryTokens) : null;
        var scored = CollectCandidates(collection, queryVector, queryTokens, ftsScores, filter);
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
        string? collection, ReadOnlySpan<float> queryVector, HashSet<string> queryTokens, Dictionary<string, double>? ftsScores, VectorCompassFilter? filter)
    {
        var scored = new List<(PersistedSlabMetadataEntry Entry, double Dense, double Lexical)>(_entries.Count);
        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (!IsEligibleEntry(e, collection, filter)) { continue; }
            var dense = ScoreDenseEntry(i, e, queryVector);
            var lexical = ScoreLexicalEntry(e, dense, queryVector.IsEmpty, queryTokens, ftsScores);
            if (dense > 0.02 || lexical > 0 || (queryVector.IsEmpty && queryTokens.Count == 0)) { scored.Add((e, dense, lexical)); }
        }

        return scored;
    }

    private double ScoreDenseEntry(int idx, PersistedSlabMetadataEntry e, ReadOnlySpan<float> queryVector)
    {
        if (queryVector.IsEmpty || e.VectorLength <= 0) { return 0.0; }
        var slot = _warmSlots[idx];
        return slot.IsQuantized
            ? QuantizedCosineSimilarity(queryVector, _warmQuantSlab.AsSpan(slot.Offset, slot.Length), slot.Scale)
            : VectorSimilarityHelpers.PositiveCosineSimilarity(queryVector, _slab.AsSpan(e.VectorOffset, e.VectorLength));
    }

    private double ScoreLexicalEntry(
        PersistedSlabMetadataEntry e, double dense, bool emptyQueryVector, HashSet<string> queryTokens, Dictionary<string, double>? ftsScores)
    {
        if (queryTokens.Count == 0) { return 0.0; }
        if (ftsScores is { Count: > 0 } && ftsScores.TryGetValue(ComposeKey(e.Collection, e.EntryId), out var fts)) { return fts; }
        var checkInline = dense > 0.14 || emptyQueryVector || _entries.Count <= 2048 || VectorSimilarityHelpers.HasTitleOverlap(queryTokens, e.Title);
        return checkInline ? VectorSimilarityHelpers.ScoreLexicalOverlap(queryTokens, e.Title, e.Text, emptyQueryScore: 0.0) : 0.0;
    }

    private static bool IsEligibleEntry(PersistedSlabMetadataEntry e, string? collection, VectorCompassFilter? filter)
        => e.InhibitedAtUnixMs is null && (string.IsNullOrWhiteSpace(collection) || string.Equals(e.Collection, collection, StringComparison.Ordinal)) && MatchesFilter(e, filter);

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
        => string.Equals(e.EntryId, entryId, StringComparison.Ordinal) || (e.Metadata is not null && e.Metadata.TryGetValue("memoryId", out var mid) && string.Equals(mid, entryId, StringComparison.Ordinal));

    private static VectorCompassHit ToHit(PersistedSlabMetadataEntry e, double score) => new(e.EntryId, e.Collection, e.Kind, e.Title, e.Text, score, e.OccurredAtUnixMs, e.Metadata);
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
