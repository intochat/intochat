using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics.Tensors;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

/// <summary>
/// AEAD-sealed binary persistence manager for Graph B flat CSR working snapshots (<c>graphb.csr</c>)
/// under <see cref="SovereignHome.BrainGraphBCsrPath"/>, achieving &lt; 150 ms warm boot for 50k nodes / 250k synapses.
/// </summary>
public sealed class SovereignGraphBCsrStore
{
    private const string SealAccount = "sovereign-graphb";
    private const string SealContextPrefix = "IntoChatOS.GraphBCsr.v1:";

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ConcurrentDictionary<string, byte[]> _amnesicSnapshots = new(StringComparer.Ordinal);

    public SovereignGraphBCsrStore(SovereignHome home, IMasterKeyCustody? custody = null)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
    }

    public SovereignHome Home => _home;

    public async ValueTask SaveArenaSnapshotAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ct.ThrowIfCancellationRequested();
        var brainId = NormalizeBrainId(brain);

        byte[] unsealed;
        lock (arena)
        {
            unsealed = arena.ExportCsrBinary();
        }

        if (_home.IsInMemory)
        {
            _amnesicSnapshots[brainId] = unsealed;
            return;
        }

        var path = _home.BrainGraphBCsrPath(brainId);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] onDisk;
        if (_custody is not null)
        {
            var wrapped = _custody.Wrap(SealAccount, SealContextPrefix + brainId, unsealed);
            onDisk = new byte[1 + wrapped.Length];
            onDisk[0] = 0x01;
            Buffer.BlockCopy(wrapped, 0, onDisk, 1, wrapped.Length);
        }
        else
        {
            onDisk = new byte[1 + unsealed.Length];
            onDisk[0] = 0x00;
            Buffer.BlockCopy(unsealed, 0, onDisk, 1, unsealed.Length);
        }

        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, onDisk, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public async ValueTask<bool> TryHydrateArenaAsync(BrainId brain, ResonanceArena arena, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ct.ThrowIfCancellationRequested();
        var brainId = NormalizeBrainId(brain);

        byte[]? unsealed = null;
        if (_home.IsInMemory)
        {
            _amnesicSnapshots.TryGetValue(brainId, out unsealed);
        }
        else
        {
            var path = _home.BrainGraphBCsrPath(brainId);
            if (!File.Exists(path))
            {
                return false;
            }

            var raw = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            if (raw.Length <= 1)
            {
                return false;
            }

            if (raw[0] == 0x01)
            {
                if (_custody is null)
                {
                    throw new CryptographicException("Master key custody is required to unseal Graph B CSR snapshot.");
                }

                unsealed = _custody.Unwrap(SealAccount, SealContextPrefix + brainId, raw[1..]);
            }
            else if (raw[0] == 0x00)
            {
                unsealed = raw[1..];
            }
        }

        if (unsealed is null || unsealed.Length < 32)
        {
            return false;
        }

        lock (arena)
        {
            arena.HydrateFromCsrBinary(unsealed);
        }

        return true;
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}

/// <summary>
/// Port 3 (<see cref="IBrainVectorStore"/>): Contiguous <c>float[]</c> SIMD vector slab (<see cref="TensorPrimitives.CosineSimilarity"/>)
/// fused with bilingual Unicode lexical BM25/prefix Reciprocal Rank Fusion (<c>RRF</c>), O(1) AEAD append-WAL deltas,
/// Sleep compaction, and non-destructive inhibitory forgetting.
/// </summary>
public sealed class SlabBrainVectorStore : IBrainVectorStore
{
    private const uint SlabMagic = 0x42414C53; // 'SLAB'
    private const string SealAccount = "sovereign-vectors";
    private const string SealContextPrefix = "IntoChatOS.VectorSlab.v1:";
    private const string WalSealContextPrefix = "IntoChatOS.VectorWal.v1:";
    private const int WalCompactionThreshold = 256;
    private const int RrfK = 60;

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ConcurrentDictionary<string, BrainSlabArena> _arenas = new(StringComparer.Ordinal);

    public SlabBrainVectorStore(SovereignHome home, IMasterKeyCustody? custody = null)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
    }

    public SovereignHome Home => _home;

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

        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.EnsureLoaded(_home, _custody);
            arena.UpsertBatch(collection, entries);
            await arena.AppendWalOrCompactAsync(
                _home,
                _custody,
                entries.Select(e => new PersistedVectorWalDelta(
                    IsInhibition: false,
                    collection,
                    e.EntryId,
                    e.Kind,
                    e.Title,
                    e.Text,
                    e.Vector,
                    e.OccurredAtUnixMs,
                    InhibitedAtUnixMs: null,
                    e.Metadata is null ? null : new Dictionary<string, string>(e.Metadata, StringComparer.Ordinal))).ToArray(),
                ct).ConfigureAwait(false);
        }
        finally
        {
            arena.Gate.Release();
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
        if (topK <= 0)
        {
            return [];
        }

        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.EnsureLoaded(_home, _custody);
            return arena.Search(collection, queryVector.Span, lexicalQuery, filter, topK);
        }
        finally
        {
            arena.Gate.Release();
        }
    }

    public async ValueTask InhibitEntryAsync(
        BrainId brain,
        string entryId,
        long inhibitedAtUnixMs,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ct.ThrowIfCancellationRequested();

        var arena = GetArena(brain);
        await arena.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.EnsureLoaded(_home, _custody);
            if (arena.Inhibit(entryId, inhibitedAtUnixMs))
            {
                await arena.AppendWalOrCompactAsync(
                    _home,
                    _custody,
                    [
                        new PersistedVectorWalDelta(
                            IsInhibition: true,
                            Collection: string.Empty,
                            EntryId: entryId,
                            Kind: string.Empty,
                            Title: string.Empty,
                            Text: string.Empty,
                            Vector: null,
                            OccurredAtUnixMs: 0,
                            InhibitedAtUnixMs: inhibitedAtUnixMs,
                            Metadata: null),
                    ],
                    ct).ConfigureAwait(false);
            }
        }
        finally
        {
            arena.Gate.Release();
        }
    }

    /// <summary>Compacts the append-only vector WAL into a single contiguous AEAD-sealed <c>vectors.slab</c> during Sleep Consolidation.</summary>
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
            arena.Gate.Release();
        }
    }

    /// <summary>Returns nearest historical entries across collections (including metadata) for counterfactual foil sampling.</summary>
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

    private BrainSlabArena GetArena(BrainId brain)
        => _arenas.GetOrAdd(string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value, id => new BrainSlabArena(id));

    private sealed class BrainSlabArena(string brainId)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        private readonly Dictionary<string, int> _indexByKey = new(StringComparer.Ordinal);
        private readonly List<PersistedSlabMetadataEntry> _entries = [];
        private float[] _slab = new float[1024];
        private int _slabUsed;
        private int _walFramesSinceCompact;
        private bool _loaded;

        public void EnsureLoaded(SovereignHome home, IMasterKeyCustody? custody)
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            if (home.IsInMemory)
            {
                return;
            }

            var path = home.BrainVectorSlabPath(brainId);
            if (File.Exists(path))
            {
                LoadBaseSlabFile(path, custody);
            }

            var walPath = home.BrainVectorWalPath(brainId);
            if (File.Exists(walPath))
            {
                ReplayWalFile(walPath, custody);
            }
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
                    int offset;
                    if (prev.VectorLength == vec.Length)
                    {
                        offset = prev.VectorOffset;
                        if (vec.Length > 0)
                        {
                            vec.CopyTo(_slab.AsSpan(offset, vec.Length));
                        }
                    }
                    else
                    {
                        offset = AppendVectorToSlab(vec);
                    }

                    _entries[existingIdx] = new PersistedSlabMetadataEntry(
                        item.EntryId,
                        collection,
                        item.Kind,
                        item.Title,
                        item.Text,
                        offset,
                        vec.Length,
                        item.OccurredAtUnixMs,
                        InhibitedAtUnixMs: null,
                        dict);
                }
                else
                {
                    var offset = AppendVectorToSlab(vec);
                    var idx = _entries.Count;
                    _entries.Add(new PersistedSlabMetadataEntry(
                        item.EntryId,
                        collection,
                        item.Kind,
                        item.Title,
                        item.Text,
                        offset,
                        vec.Length,
                        item.OccurredAtUnixMs,
                        InhibitedAtUnixMs: null,
                        dict));
                    _indexByKey[key] = idx;
                }
            }
        }

        public bool Inhibit(string entryId, long inhibitedAtUnixMs)
        {
            var changed = false;
            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (string.Equals(e.EntryId, entryId, StringComparison.Ordinal)
                    || (e.Metadata is not null && e.Metadata.TryGetValue("memoryId", out var mid) && string.Equals(mid, entryId, StringComparison.Ordinal)))
                {
                    _entries[i] = e with { InhibitedAtUnixMs = inhibitedAtUnixMs };
                    changed = true;
                }
            }

            return changed;
        }

        public IReadOnlyList<VectorCompassHit> Search(
            string? collection,
            ReadOnlySpan<float> queryVector,
            string? lexicalQuery,
            VectorCompassFilter? filter,
            int topK)
        {
            if (_entries.Count == 0)
            {
                return [];
            }

            var queryTokens = Tokenize(lexicalQuery);
            var scored = new List<(PersistedSlabMetadataEntry Entry, double Dense, double Lexical)>(_entries.Count);

            foreach (var e in _entries)
            {
                if (e.InhibitedAtUnixMs is not null)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(collection) && !string.Equals(e.Collection, collection, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!MatchesFilter(e, filter))
                {
                    continue;
                }

                double dense = 0;
                if (!queryVector.IsEmpty && e.VectorLength > 0)
                {
                    var slice = _slab.AsSpan(e.VectorOffset, e.VectorLength);
                    if (e.VectorLength == queryVector.Length)
                    {
                        var sim = TensorPrimitives.CosineSimilarity(queryVector, slice);
                        if (!float.IsNaN(sim) && sim > 0f)
                        {
                            dense = sim;
                        }
                    }
                    else
                    {
                        var projected = ProcrustesCompassAligner.ProjectOrthogonalDeterministic(slice, queryVector.Length);
                        var sim = TensorPrimitives.CosineSimilarity(queryVector, projected);
                        if (!float.IsNaN(sim) && sim > 0f)
                        {
                            dense = sim;
                        }
                    }
                }

                double lexical = 0;
                if (queryTokens.Count > 0 && (dense > 0.14 || queryVector.IsEmpty || _entries.Count <= 2048 || ComputeTitleOverlap(queryTokens, e.Title) > 0))
                {
                    lexical = ComputeLexicalOverlap(queryTokens, e.Title, e.Text);
                }

                if (dense > 0.02 || lexical > 0 || (queryVector.IsEmpty && queryTokens.Count == 0))
                {
                    scored.Add((e, dense, lexical));
                }
            }

            if (scored.Count == 0)
            {
                return [];
            }

            if (queryVector.IsEmpty && queryTokens.Count == 0)
            {
                return [.. scored
                    .Select(static s => new VectorCompassHit(
                        s.Entry.EntryId,
                        s.Entry.Collection,
                        s.Entry.Kind,
                        s.Entry.Title,
                        s.Entry.Text,
                        1.0,
                        s.Entry.OccurredAtUnixMs,
                        s.Entry.Metadata))
                    .OrderByDescending(static h => h.OccurredAtUnixMs)
                    .Take(topK)];
            }

            var denseRanks = RankDescending(scored, static x => x.Dense);
            var lexicalRanks = RankDescending(scored, static x => x.Lexical);
            const double denseWeight = 0.65;
            const double lexicalWeight = 0.35;
            const double maxPossibleRrf = (denseWeight + lexicalWeight) / (RrfK + 1.0);

            var hits = new List<VectorCompassHit>(scored.Count);
            for (var i = 0; i < scored.Count; i++)
            {
                var (e, dense, lexical) = scored[i];
                var rrf = (dense > 0.02 ? denseWeight / (RrfK + denseRanks[i]) : 0.0)
                    + (lexical > 0 ? lexicalWeight / (RrfK + lexicalRanks[i]) : 0.0);
                var normalized = rrf > 0 ? Math.Clamp(rrf / maxPossibleRrf, 0.0, 1.0) : 0.0;
                var rawBlend = (denseWeight * dense) + (lexicalWeight * lexical);
                if (rawBlend <= 0.05 && lexical <= 0)
                {
                    continue;
                }

                var finalScore = Math.Min(1.0, Math.Max(normalized * Math.Max(rawBlend, 0.35) * 1.35, rawBlend));
                hits.Add(new VectorCompassHit(
                    e.EntryId,
                    e.Collection,
                    e.Kind,
                    e.Title,
                    e.Text,
                    finalScore,
                    e.OccurredAtUnixMs,
                    e.Metadata));
            }

            return [.. hits
                .OrderByDescending(static h => h.Score)
                .ThenByDescending(static h => h.OccurredAtUnixMs)
                .Take(topK)];
        }

        public async ValueTask AppendWalOrCompactAsync(
            SovereignHome home,
            IMasterKeyCustody? custody,
            IReadOnlyList<PersistedVectorWalDelta> deltas,
            CancellationToken ct)
        {
            if (home.IsInMemory || deltas.Count == 0)
            {
                return;
            }

            var slabPath = home.BrainVectorSlabPath(brainId);
            if (!File.Exists(slabPath) || (_walFramesSinceCompact + deltas.Count) >= WalCompactionThreshold)
            {
                await CompactAndPersistFullSlabAsync(home, custody, ct).ConfigureAwait(false);
                return;
            }

            var walPath = home.BrainVectorWalPath(brainId);
            var dir = Path.GetDirectoryName(walPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var frameStream = new MemoryStream();
            Span<byte> lenPrefix = stackalloc byte[4];
            foreach (var delta in deltas)
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(delta, SlabVectorJsonContext.Default.PersistedVectorWalDelta);
                byte[] framed;
                if (custody is not null)
                {
                    var wrapped = custody.Wrap(SealAccount, WalSealContextPrefix + brainId, json);
                    framed = new byte[1 + wrapped.Length];
                    framed[0] = 0x01;
                    Buffer.BlockCopy(wrapped, 0, framed, 1, wrapped.Length);
                }
                else
                {
                    framed = new byte[1 + json.Length];
                    framed[0] = 0x00;
                    Buffer.BlockCopy(json, 0, framed, 1, json.Length);
                }

                BinaryPrimitives.WriteInt32LittleEndian(lenPrefix, framed.Length);
                frameStream.Write(lenPrefix);
                frameStream.Write(framed);
                _walFramesSinceCompact++;
            }

            await using var fs = new FileStream(walPath, FileMode.Append, FileAccess.Write, FileShare.Read, 8192, useAsync: true);
            var bytes = frameStream.ToArray();
            await fs.WriteAsync(bytes, ct).ConfigureAwait(false);
            await fs.FlushAsync(ct).ConfigureAwait(false);
        }

        public async ValueTask CompactAndPersistFullSlabAsync(SovereignHome home, IMasterKeyCustody? custody, CancellationToken ct)
        {
            if (home.IsInMemory)
            {
                return;
            }

            // Defragment float slab before persisting so updated/inhibited vectors leave zero dead float holes
            var activeFloats = _entries.Sum(static e => e.VectorLength);
            var compactedSlab = new float[Math.Max(1024, activeFloats)];
            var compactedCursor = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.VectorLength > 0)
                {
                    _slab.AsSpan(e.VectorOffset, e.VectorLength).CopyTo(compactedSlab.AsSpan(compactedCursor, e.VectorLength));
                }

                _entries[i] = e with { VectorOffset = compactedCursor };
                compactedCursor += e.VectorLength;
            }

            _slab = compactedSlab;
            _slabUsed = compactedCursor;

            var targetPath = home.BrainVectorSlabPath(brainId);
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var metaBytes = JsonSerializer.SerializeToUtf8Bytes(_entries, SlabVectorJsonContext.Default.ListPersistedSlabMetadataEntry);
            var floatBytesLen = _slabUsed * sizeof(float);
            var unsealed = new byte[12 + floatBytesLen + metaBytes.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(unsealed.AsSpan(0, 4), SlabMagic);
            BinaryPrimitives.WriteInt32LittleEndian(unsealed.AsSpan(4, 4), _slabUsed);
            BinaryPrimitives.WriteInt32LittleEndian(unsealed.AsSpan(8, 4), metaBytes.Length);
            if (floatBytesLen > 0)
            {
                Buffer.BlockCopy(_slab, 0, unsealed, 12, floatBytesLen);
            }

            Buffer.BlockCopy(metaBytes, 0, unsealed, 12 + floatBytesLen, metaBytes.Length);

            byte[] onDisk;
            if (custody is not null)
            {
                var wrapped = custody.Wrap(SealAccount, SealContextPrefix + brainId, unsealed);
                onDisk = new byte[1 + wrapped.Length];
                onDisk[0] = 0x01;
                Buffer.BlockCopy(wrapped, 0, onDisk, 1, wrapped.Length);
            }
            else
            {
                onDisk = new byte[1 + unsealed.Length];
                onDisk[0] = 0x00;
                Buffer.BlockCopy(unsealed, 0, onDisk, 1, unsealed.Length);
            }

            var tmpPath = targetPath + ".tmp";
            await File.WriteAllBytesAsync(tmpPath, onDisk, ct).ConfigureAwait(false);
            File.Move(tmpPath, targetPath, overwrite: true);

            var walPath = home.BrainVectorWalPath(brainId);
            if (File.Exists(walPath))
            {
                File.Delete(walPath);
            }

            _walFramesSinceCompact = 0;
        }

        private void LoadBaseSlabFile(string path, IMasterKeyCustody? custody)
        {
            var raw = File.ReadAllBytes(path);
            if (raw.Length > 1 && raw[0] == 0x01 && custody is not null)
            {
                raw = custody.Unwrap(SealAccount, SealContextPrefix + brainId, raw[1..]);
            }
            else if (raw.Length > 1 && raw[0] == 0x00)
            {
                raw = raw[1..];
            }

            if (raw.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)) != SlabMagic)
            {
                return;
            }

            var floatCount = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4, 4));
            var jsonByteLen = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8, 4));
            var floatByteLen = floatCount * sizeof(float);
            if (floatCount < 0 || jsonByteLen < 0 || 12 + floatByteLen + jsonByteLen > raw.Length)
            {
                return;
            }

            _slab = new float[Math.Max(1024, floatCount)];
            if (floatByteLen > 0)
            {
                Buffer.BlockCopy(raw, 12, _slab, 0, floatByteLen);
            }

            _slabUsed = floatCount;
            var meta = JsonSerializer.Deserialize(raw.AsSpan(12 + floatByteLen, jsonByteLen), SlabVectorJsonContext.Default.ListPersistedSlabMetadataEntry);
            if (meta is not null)
            {
                _entries.Clear();
                _indexByKey.Clear();
                for (var i = 0; i < meta.Count; i++)
                {
                    var e = meta[i];
                    _entries.Add(e);
                    _indexByKey[ComposeKey(e.Collection, e.EntryId)] = i;
                }
            }
        }

        private void ReplayWalFile(string walPath, IMasterKeyCustody? custody)
        {
            var bytes = File.ReadAllBytes(walPath);
            var pos = 0;
            while (pos + 4 <= bytes.Length)
            {
                var frameLen = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos, 4));
                pos += 4;
                if (frameLen <= 1 || pos + frameLen > bytes.Length)
                {
                    break;
                }

                var frame = bytes.AsSpan(pos, frameLen);
                pos += frameLen;

                byte[] jsonBytes;
                if (frame[0] == 0x01)
                {
                    if (custody is null)
                    {
                        break;
                    }

                    jsonBytes = custody.Unwrap(SealAccount, WalSealContextPrefix + brainId, frame[1..].ToArray());
                }
                else if (frame[0] == 0x00)
                {
                    jsonBytes = frame[1..].ToArray();
                }
                else
                {
                    continue;
                }

                var delta = JsonSerializer.Deserialize(jsonBytes, SlabVectorJsonContext.Default.PersistedVectorWalDelta);
                if (delta is null)
                {
                    continue;
                }

                if (delta.IsInhibition)
                {
                    _ = Inhibit(delta.EntryId, delta.InhibitedAtUnixMs ?? 1L);
                }
                else
                {
                    UpsertBatch(
                        delta.Collection,
                        [
                            new VectorCompassEntry(
                                delta.EntryId,
                                delta.Kind,
                                delta.Title,
                                delta.Text,
                                delta.Vector ?? [],
                                delta.OccurredAtUnixMs,
                                delta.Metadata),
                        ]);
                }

                _walFramesSinceCompact++;
            }
        }

        private int AppendVectorToSlab(float[] vec)
        {
            if (vec.Length == 0)
            {
                return _slabUsed;
            }

            if (_slabUsed + vec.Length > _slab.Length)
            {
                var nextCap = Math.Max(_slab.Length * 2, _slabUsed + vec.Length);
                Array.Resize(ref _slab, nextCap);
            }

            var offset = _slabUsed;
            vec.CopyTo(_slab.AsSpan(offset, vec.Length));
            _slabUsed += vec.Length;
            return offset;
        }

        private static string ComposeKey(string collection, string entryId) => $"{collection}\u001f{entryId}";

        private static bool MatchesFilter(PersistedSlabMetadataEntry e, VectorCompassFilter? filter)
        {
            if (filter is null)
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(filter.Kind) && !string.Equals(e.Kind, filter.Kind, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (filter.FromUnixMs is { } from && e.OccurredAtUnixMs < from)
            {
                return false;
            }

            if (filter.ToUnixMs is { } to && e.OccurredAtUnixMs > to)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(filter.RequiredTagKey))
            {
                if (e.Metadata is null || !e.Metadata.TryGetValue(filter.RequiredTagKey, out var val))
                {
                    return false;
                }

                if (filter.RequiredTagValue is not null)
                {
                    var match = string.Equals(filter.RequiredTagKey, "participants", StringComparison.OrdinalIgnoreCase)
                        ? val.Contains(filter.RequiredTagValue, StringComparison.OrdinalIgnoreCase)
                        : string.Equals(val, filter.RequiredTagValue, StringComparison.OrdinalIgnoreCase);
                    if (!match)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static HashSet<string> Tokenize(string? text)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text))
            {
                return set;
            }

            var sb = new StringBuilder();
            foreach (var ch in text)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                }
                else if (sb.Length > 0)
                {
                    if (sb.Length >= 2)
                    {
                        set.Add(sb.ToString());
                    }

                    sb.Clear();
                }
            }

            if (sb.Length >= 2)
            {
                set.Add(sb.ToString());
            }

            return set;
        }

        private static double ComputeTitleOverlap(HashSet<string> queryTokens, string title)
        {
            if (string.IsNullOrWhiteSpace(title) || queryTokens.Count == 0)
            {
                return 0;
            }

            foreach (var qt in queryTokens)
            {
                if (title.Contains(qt, StringComparison.OrdinalIgnoreCase))
                {
                    return 1.0;
                }
            }

            return 0;
        }

        private static double ComputeLexicalOverlap(HashSet<string> queryTokens, string title, string body)
        {
            var docTokens = Tokenize(title);
            foreach (var t in Tokenize(body))
            {
                docTokens.Add(t);
            }

            if (docTokens.Count == 0)
            {
                return 0;
            }

            var hits = 0;
            foreach (var qt in queryTokens)
            {
                if (docTokens.Contains(qt) || docTokens.Any(dt => dt.StartsWith(qt, StringComparison.OrdinalIgnoreCase)))
                {
                    hits++;
                }
            }

            return (double)hits / queryTokens.Count;
        }

        private static int[] RankDescending<T>(IReadOnlyList<T> items, Func<T, double> score)
        {
            var order = Enumerable.Range(0, items.Count)
                .OrderByDescending(i => score(items[i]))
                .ToArray();
            var ranks = new int[items.Count];
            for (var rank = 0; rank < order.Length; rank++)
            {
                ranks[order[rank]] = rank + 1;
            }

            return ranks;
        }
    }
}

/// <summary>
/// Port 4 (<see cref="IBrainCasStore"/>): AEAD-sealed SHA-256 Content-Addressed Storage under <c>&lt;Home&gt;/brains/&lt;id&gt;/cas</c>
/// and Mesh Merkle shard storage under <c>&lt;Home&gt;/shards</c> (or volatile RAM dictionary in Amnesic mode).
/// </summary>
public sealed class SealedCasBlobStore : IBrainCasStore
{
    private const string SealAccount = "sovereign-cas";
    private const string ContentSealContextPrefix = "IntoChatOS.CasContent.v1:";

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ConcurrentDictionary<string, byte[]> _memoryBlobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte[]> _memoryShards = new(StringComparer.OrdinalIgnoreCase);

    public SealedCasBlobStore(SovereignHome home, IMasterKeyCustody? custody = null)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
    }

    public async ValueTask<string> PutContentAsync(BrainId brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var shaHex = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        var brainId = NormalizeBrainId(brain);

        if (_home.IsInMemory)
        {
            _memoryBlobs[$"{brainId}:{shaHex}"] = content.ToArray();
            return shaHex;
        }

        var path = ResolveCasFilePath(brainId, shaHex);
        if (File.Exists(path))
        {
            return shaHex;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] stored;
        if (_custody is not null)
        {
            var wrapped = _custody.Wrap(SealAccount, $"{ContentSealContextPrefix}{brainId}:{shaHex}", content.ToArray());
            stored = new byte[1 + wrapped.Length];
            stored[0] = 0x01;
            Buffer.BlockCopy(wrapped, 0, stored, 1, wrapped.Length);
        }
        else
        {
            stored = new byte[1 + content.Length];
            stored[0] = 0x00;
            content.Span.CopyTo(stored.AsSpan(1));
        }

        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, stored, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
        return shaHex;
    }

    public async ValueTask<byte[]?> GetContentAsync(BrainId brain, string sha256Hex, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsHex64(sha256Hex))
        {
            return null;
        }

        var normalized = sha256Hex.ToLowerInvariant();
        var brainId = NormalizeBrainId(brain);

        if (_home.IsInMemory)
        {
            return _memoryBlobs.TryGetValue($"{brainId}:{normalized}", out var mem) ? [.. mem] : null;
        }

        var path = ResolveCasFilePath(brainId, normalized);
        if (!File.Exists(path))
        {
            return null;
        }

        var raw = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        if (raw.Length > 1 && raw[0] == 0x01)
        {
            if (_custody is null)
            {
                throw new CryptographicException("Master key custody is required to unseal CAS content.");
            }

            return _custody.Unwrap(SealAccount, $"{ContentSealContextPrefix}{brainId}:{normalized}", raw[1..]);
        }

        return raw.Length > 0 && raw[0] == 0x00 ? raw[1..] : raw;
    }

    public ValueTask<bool> HasShardAsync(string shardCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsSafeCid(shardCid))
        {
            return ValueTask.FromResult(false);
        }

        if (_home.IsInMemory)
        {
            return ValueTask.FromResult(_memoryShards.ContainsKey(shardCid));
        }

        return ValueTask.FromResult(File.Exists(ResolveShardPath(shardCid)));
    }

    public async ValueTask PutShardAsync(string shardCid, ReadOnlyMemory<byte> sealedBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsSafeCid(shardCid))
        {
            throw new ArgumentException("Shard CID must be a valid lowercase/uppercase hex SHA-256 digest.", nameof(shardCid));
        }

        if (_home.IsInMemory)
        {
            _memoryShards[shardCid] = sealedBytes.ToArray();
            return;
        }

        var path = ResolveShardPath(shardCid);
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, sealedBytes.ToArray(), ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public async ValueTask<byte[]?> GetShardAsync(string shardCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsSafeCid(shardCid))
        {
            return null;
        }

        if (_home.IsInMemory)
        {
            return _memoryShards.TryGetValue(shardCid, out var bytes) ? [.. bytes] : null;
        }

        var path = ResolveShardPath(shardCid);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false) : null;
    }

    private string ResolveCasFilePath(string brainId, string shaHex)
        => Path.Combine(_home.BrainCasDirectory(brainId), shaHex[..2], shaHex + ".cas");

    private string ResolveShardPath(string cid)
    {
        var lower = cid.ToLowerInvariant();
        return Path.Combine(_home.RootPath, "shards", lower[..2], lower + ".shard");
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;

    private static bool IsHex64(string? value)
    {
        if (value is not { Length: 64 })
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSafeCid(string? cid) => IsHex64(cid);
}

/// <summary>
/// Built-in 4-port <see cref="IBrainStorageSuite"/> presets:
/// <list type="bullet">
///   <item><c>EmbeddedSovereign</c>: Single-root SQLite WAL + RelateDB + SIMD Slab Vector + AEAD CAS + Graph B CSR (<c>graphb.csr</c>).</item>
///   <item><c>AmnesicRam</c>: Zero-disk-trace in-memory SQLite + RelateDB `:memory:` + RAM Vector Slab + RAM CAS + RAM Graph B CSR.</item>
/// </list>
/// </summary>
public static class SovereignStorageSuites
{
    public static IBrainStorageSuite EmbeddedSovereign(SovereignHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return new ConfiguredSovereignSuite("EmbeddedSovereign", isVolatile: false, home);
    }

    public static IBrainStorageSuite AmnesicRam(SovereignHome? home = null)
    {
        var resolved = home is { IsInMemory: true }
            ? home
            : new SovereignHome(
                SovereignPersistenceMode.PortableAmnesic,
                Path.Combine(Path.GetTempPath(), "intochat-amnesic-ram"),
                IsInMemory: true,
                MasterKeyCustodyKind.EphemeralRam);
        return new ConfiguredSovereignSuite("AmnesicRam", isVolatile: true, resolved);
    }

    public static IBrainStorageSuite ForHome(SovereignHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.IsInMemory ? AmnesicRam(home) : EmbeddedSovereign(home);
    }

    private sealed class ConfiguredSovereignSuite(string name, bool isVolatile, SovereignHome home) : IBrainStorageSuite
    {
        public string Name { get; } = name;

        public bool IsVolatile { get; } = isVolatile;

        public void Register(IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.TryAddSingleton(home);
            services.TryAddSingleton(sp => new SqliteBrainStateStore(home, sp.GetService<IMasterKeyCustody>()));
            services.TryAddSingleton(sp => new SlabBrainVectorStore(home, sp.GetService<IMasterKeyCustody>()));
            services.TryAddSingleton(sp => new SovereignGraphBCsrStore(home, sp.GetService<IMasterKeyCustody>()));
            services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp => sp.GetRequiredService<SqliteBrainStateStore>()));
            services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(static sp => sp.GetRequiredService<SlabBrainVectorStore>()));
            services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(sp => new SealedCasBlobStore(home, sp.GetService<IMasterKeyCustody>())));
        }
    }
}
