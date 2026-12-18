using System.Collections.Concurrent;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Host.Storage;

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
