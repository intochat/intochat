using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans;

public interface IBrainKeyCustody
{
    byte[] Wrap(string accountId, string context, byte[] secret);
    byte[] Unwrap(string accountId, string context, byte[] wrapped);
}

public sealed class BrainStoreOptions
{
    public string Directory { get; set; } = StateHome.Default().State;
    public long CheckpointBytesThreshold { get; set; } = 2 * 1024 * 1024;
    public int CheckpointEntriesThreshold { get; set; } = 500;
    public TimeSpan? CheckpointInterval { get; set; }
}

internal sealed class ConfiguredBrainKeyCustody(IConfiguration configuration, IServiceProvider services) : IBrainKeyCustody
{
    public byte[] Wrap(string accountId, string context, byte[] secret) => Aead.SealFrame(Master(accountId), context, secret);
    public byte[] Unwrap(string accountId, string context, byte[] wrapped) => Aead.OpenFrame(Master(accountId), context, wrapped);

    private byte[] Master(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        var masterKeyKey = RuntimeOptions.From(services).MasterKeyKey;
        var root = configuration[masterKeyKey];
        if (string.IsNullOrWhiteSpace(root)) { throw new InvalidOperationException($"{masterKeyKey} is not set; the brain store cannot open a key."); }
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(root), 32, info: Encoding.UTF8.GetBytes($"master|{accountId}"));
    }
}

public sealed class BrainStorageKeys(IBrainKeyCustody custody, IOptions<BrainStoreOptions> options)
{
    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.Ordinal);

    internal static string BrainOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var separator = key.IndexOf('/', StringComparison.Ordinal);
        return separator < 0 ? key : key[..separator];
    }

    internal string DirectoryOf(string brainId)
    {
        if (string.IsNullOrEmpty(brainId) || brainId.Length > 200 || brainId.Any(char.IsControl) || brainId.Contains('/', StringComparison.Ordinal))
        { throw new ArgumentException("Invalid brain scope.", nameof(brainId)); }
        return Path.Combine(Path.GetFullPath(options.Value.Directory), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(brainId))).ToLowerInvariant());
    }

    public Task<byte[]?> TryGetExisting(string brainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(brainId) && _cache.TryGetValue(brainId, out var cached)) { return Task.FromResult<byte[]?>(cached); }
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(TryReadExistingLocked(brainId));
        }
    }

    private byte[]? TryReadExistingLocked(string brainId)
    {
        if (_cache.TryGetValue(brainId, out var cached)) { return cached; }
        if (string.IsNullOrWhiteSpace(options.Value.Directory)) { return null; }
        var path = Path.Combine(DirectoryOf(brainId), "brain.key");
        if (!File.Exists(path)) { return null; }
        var unwrapped = custody.Unwrap(brainId, "brain-store-key|" + brainId, File.ReadAllBytes(path));
        _cache[brainId] = unwrapped;
        return unwrapped;
    }

    public Task<byte[]> GetOrCreate(string brainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(brainId) && _cache.TryGetValue(brainId, out var cached)) { return Task.FromResult(cached); }
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(GetOrCreateLocked(brainId));
        }
    }

    private byte[] GetOrCreateLocked(string brainId)
    {
        if (_cache.TryGetValue(brainId, out var cached)) { return cached; }
        if (string.IsNullOrWhiteSpace(options.Value.Directory))
        {
            var ephemeralKey = RandomNumberGenerator.GetBytes(32);
            _cache[brainId] = ephemeralKey;
            return ephemeralKey;
        }
        var directory = DirectoryOf(brainId);
        _ = Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "brain.key");
        var context = "brain-store-key|" + brainId;
        if (File.Exists(path)) { return CacheUnwrapped(brainId, context, path); }
        if (Directory.EnumerateFiles(directory).Any(file => Path.GetExtension(file) is ".log" or ".snapshot"))
        { throw new CryptographicException("The brain key is missing; existing state must not be opened with a replacement key."); }
        return WriteNewKeyLocked(brainId, context, path);
    }

    private byte[] CacheUnwrapped(string brainId, string context, string path)
    {
        var existing = custody.Unwrap(brainId, context, File.ReadAllBytes(path));
        _cache[brainId] = existing;
        return existing;
    }

    private byte[] WriteNewKeyLocked(string brainId, string context, string path)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(pending, custody.Wrap(brainId, context, key));
        try { File.Move(pending, path); }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(pending);
            return CacheUnwrapped(brainId, context, path);
        }
        _cache[brainId] = key;
        return key;
    }
}
