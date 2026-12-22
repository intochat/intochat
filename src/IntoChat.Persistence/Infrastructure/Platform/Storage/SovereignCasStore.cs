using System.Collections.Concurrent;
using System.Security.Cryptography;
using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.Host.Custody;
using IntoChat.Host.Persistence;
using IntoChat.Host.Strategies;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Storage;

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

        var stored = CustodySealedFileStore.WrapPayload(_custody, SealAccount, $"{ContentSealContextPrefix}{brainId}:{shaHex}", content.Span);
        await CustodySealedFileStore.WriteAtomicAsync(path, stored, ct).ConfigureAwait(false);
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
        return CustodySealedFileStore.UnwrapPayload(_custody, SealAccount, $"{ContentSealContextPrefix}{brainId}:{normalized}", raw, "Master key custody is required to unseal CAS content.");
    }

    public ValueTask<bool> HasShardAsync(string shardCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsHex64(shardCid))
        {
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(_home.IsInMemory ? _memoryShards.ContainsKey(shardCid) : File.Exists(ResolveShardPath(shardCid)));
    }

    public async ValueTask PutShardAsync(string shardCid, ReadOnlyMemory<byte> sealedBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsHex64(shardCid))
        {
            throw new ArgumentException("Shard CID must be a valid lowercase/uppercase hex SHA-256 digest.", nameof(shardCid));
        }

        if (_home.IsInMemory)
        {
            _memoryShards[shardCid] = sealedBytes.ToArray();
            return;
        }

        var path = ResolveShardPath(shardCid);
        if (!File.Exists(path))
        {
            await CustodySealedFileStore.WriteAtomicAsync(path, sealedBytes.ToArray(), ct).ConfigureAwait(false);
        }
    }

    public async ValueTask<byte[]?> GetShardAsync(string shardCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsHex64(shardCid))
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
        => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}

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
            : new SovereignHome(SovereignPersistenceMode.PortableAmnesic, Path.Combine(Path.GetTempPath(), "intochat-amnesic-ram"), IsInMemory: true, MasterKeyCustodyKind.EphemeralRam);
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
            _ = services.AddSingleton(home);
            services.TryAddSingleton<IntoChat.Modules.Infrastructure.Storage.InMemoryBrainStateStore>();
            services.TryAddSingleton(sp => new SlabBrainVectorStore(home, sp.GetService<IMasterKeyCustody>()));
            services.TryAddSingleton(sp => new SovereignGraphBCsrStore(home, sp.GetService<IMasterKeyCustody>()));
            services.TryAddSingleton<InMemoryBrainPersistenceStore>();
            services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(static sp =>
                sp.GetService<IntoChat.Modules.Infrastructure.Storage.PostgresBrainStateStore>()
                ?? (IBrainStateStore)sp.GetRequiredService<IntoChat.Modules.Infrastructure.Storage.InMemoryBrainStateStore>()));
            services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(static sp => sp.GetRequiredService<SlabBrainVectorStore>()));
            services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(sp => new SealedCasBlobStore(home, sp.GetService<IMasterKeyCustody>())));
            services.Replace(ServiceDescriptor.Singleton<IBrainPersistenceStore>(static sp => sp.GetRequiredService<InMemoryBrainPersistenceStore>()));
        }
    }
}
