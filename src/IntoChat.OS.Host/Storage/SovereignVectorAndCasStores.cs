using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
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

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<PersistedSlabMetadataEntry>))]
internal sealed partial class SlabVectorJsonContext : JsonSerializerContext;

/// <summary>
/// Port 3 (<see cref="IBrainVectorStore"/>): Contiguous <c>float[]</c> SIMD vector slab (<see cref="TensorPrimitives.CosineSimilarity"/>)
/// fused with Unicode lexical BM25/overlap Reciprocal Rank Fusion (<c>RRF</c>) and non-destructive inhibitory forgetting.
/// </summary>
public sealed class SlabBrainVectorStore : IBrainVectorStore
{
    private const uint SlabMagic = 0x42414C53; // 'SLAB'
    private const string SealAccount = "sovereign-vectors";
    private const string SealContextPrefix = "IntoChatOS.VectorSlab.v1:";
    private const int RrfK = 60;

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ConcurrentDictionary<string, BrainSlabArena> _arenas = new(StringComparer.Ordinal);

    public SlabBrainVectorStore(SovereignHome home, IMasterKeyCustody? custody = null)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
    }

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
            await arena.PersistIfDiskBackedAsync(_home, _custody, ct).ConfigureAwait(false);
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
                await arena.PersistIfDiskBackedAsync(_home, _custody, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            arena.Gate.Release();
        }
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
            if (!File.Exists(path))
            {
                return;
            }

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
                        vec.CopyTo(_slab.AsSpan(offset, vec.Length));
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
                if (!queryVector.IsEmpty && e.VectorLength == queryVector.Length && e.VectorLength > 0)
                {
                    var slice = _slab.AsSpan(e.VectorOffset, e.VectorLength);
                    var sim = TensorPrimitives.CosineSimilarity(queryVector, slice);
                    if (!float.IsNaN(sim) && sim > 0f)
                    {
                        dense = sim;
                    }
                }

                double lexical = 0;
                if (queryTokens.Count > 0)
                {
                    lexical = ComputeLexicalOverlap(queryTokens, e.Title, e.Text);
                }

                if (dense > 0 || lexical > 0 || (queryVector.IsEmpty && queryTokens.Count == 0))
                {
                    scored.Add((e, dense, lexical));
                }
            }

            if (scored.Count == 0)
            {
                return [];
            }

            var denseRanks = RankDescending(scored, static x => x.Dense);
            var lexicalRanks = RankDescending(scored, static x => x.Lexical);
            const double maxPossibleRrf = 2.0 / (RrfK + 1.0);

            var hits = new List<VectorCompassHit>(scored.Count);
            for (var i = 0; i < scored.Count; i++)
            {
                var (e, dense, lexical) = scored[i];
                var rrf = (dense > 0 ? 1.0 / (RrfK + denseRanks[i]) : 0.0)
                    + (lexical > 0 ? 1.0 / (RrfK + lexicalRanks[i]) : 0.0);
                var normalized = rrf > 0 ? Math.Min(1.0, rrf / maxPossibleRrf) : 0.01;
                hits.Add(new VectorCompassHit(
                    e.EntryId,
                    e.Collection,
                    e.Kind,
                    e.Title,
                    e.Text,
                    normalized,
                    e.OccurredAtUnixMs,
                    e.Metadata));
            }

            return [.. hits
                .OrderByDescending(static h => h.Score)
                .ThenByDescending(static h => h.OccurredAtUnixMs)
                .Take(topK)];
        }

        public async ValueTask PersistIfDiskBackedAsync(SovereignHome home, IMasterKeyCustody? custody, CancellationToken ct)
        {
            if (home.IsInMemory)
            {
                return;
            }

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
                if (e.Metadata is null
                    || !e.Metadata.TryGetValue(filter.RequiredTagKey, out var val)
                    || (filter.RequiredTagValue is not null && !string.Equals(val, filter.RequiredTagValue, StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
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
                if (docTokens.Contains(qt))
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
///   <item><c>EmbeddedSovereign</c>: Single-root SQLite WAL + RelateDB + SIMD Slab Vector + AEAD CAS (Portable USB &amp; Main OS).</item>
///   <item><c>AmnesicRam</c>: Zero-disk-trace in-memory SQLite + RelateDB `:memory:` + RAM Vector Slab + RAM CAS.</item>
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
            services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp => sp.GetRequiredService<SqliteBrainStateStore>()));
            services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(sp => new SlabBrainVectorStore(home, sp.GetService<IMasterKeyCustody>())));
            services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(sp => new SealedCasBlobStore(home, sp.GetService<IMasterKeyCustody>())));
        }
    }
}
