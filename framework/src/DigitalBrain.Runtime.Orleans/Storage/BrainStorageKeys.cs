using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>Holds the root that wraps each brain's journal key. A host may supply hardware custody (a TPM) instead of the default.</summary>
public interface IBrainKeyCustody
{
    /// <summary>Wraps <paramref name="secret"/> for <paramref name="accountId"/> under the authenticated <paramref name="context"/>.</summary>
    byte[] Wrap(string accountId, string context, byte[] secret);

    /// <summary>Unwraps what <see cref="Wrap"/> produced with the same account and context.</summary>
    byte[] Unwrap(string accountId, string context, byte[] wrapped);
}

/// <summary>Where the brain journals live: <c>&lt;Home&gt;/state</c>, set from the configured home key by <c>AddBrainStorage</c>.</summary>
public sealed class BrainStoreOptions
{
    /// <summary>The brain store directory.</summary>
    public string Directory { get; set; } = StateHome.Default().State;

    /// <summary>When uncompacted journal bytes reach or exceed this threshold, an automatic checkpoint is triggered. Default 2 MiB.</summary>
    public long CheckpointBytesThreshold { get; set; } = 2 * 1024 * 1024;

    /// <summary>When uncompacted journal entries reach or exceed this threshold, an automatic checkpoint is triggered. Default 500 entries.</summary>
    public int CheckpointEntriesThreshold { get; set; } = 500;

    /// <summary>Optional elapsed interval after which uncompacted tail entries trigger a periodic checkpoint even below byte or entry thresholds.</summary>
    public TimeSpan? CheckpointInterval { get; set; }
}

// Default custody: an HKDF-derived master per account from the configured master key (the os configured custody's derivation).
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

/// <summary>Derives and caches per-brain storage encryption keys wrapped by <see cref="IBrainKeyCustody"/>.</summary>
public sealed class BrainStorageKeys(IBrainKeyCustody custody, IOptions<BrainStoreOptions> options)
{
    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.Ordinal);

    // The brain a grain key belongs to: its first '/'-segment, or the whole key.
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

    /// <summary>
    /// Read-only lookup for an existing persisted brain storage key. Returns <see langword="null"/> if the key
    /// file does not exist and NEVER creates directories or generates a new key (safe for legacy dual-open unwrapping).
    /// </summary>
    public Task<byte[]?> TryGetExisting(string brainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(brainId) && _cache.TryGetValue(brainId, out var cached))
        {
            return Task.FromResult<byte[]?>(cached);
        }

        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            if (_cache.TryGetValue(brainId, out cached))
            {
                return Task.FromResult<byte[]?>(cached);
            }

            if (string.IsNullOrWhiteSpace(options.Value.Directory))
            {
                return Task.FromResult<byte[]?>(null);
            }

            var directory = DirectoryOf(brainId);
            var path = Path.Combine(directory, "brain.key");
            if (!File.Exists(path))
            {
                return Task.FromResult<byte[]?>(null);
            }

            var context = "brain-store-key|" + brainId;
            var unwrapped = custody.Unwrap(brainId, context, File.ReadAllBytes(path));
            _cache[brainId] = unwrapped;
            return Task.FromResult<byte[]?>(unwrapped);
        }
    }

    /// <summary>Loads or creates and persists the symmetric storage key for <paramref name="brainId"/>.</summary>
    public Task<byte[]> GetOrCreate(string brainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(brainId) && _cache.TryGetValue(brainId, out var cached))
        {
            return Task.FromResult(cached);
        }

        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            if (_cache.TryGetValue(brainId, out cached))
            {
                return Task.FromResult(cached);
            }

            if (string.IsNullOrWhiteSpace(options.Value.Directory))
            {
                var ephemeralKey = RandomNumberGenerator.GetBytes(32);
                _cache[brainId] = ephemeralKey;
                return Task.FromResult(ephemeralKey);
            }

            var directory = DirectoryOf(brainId);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "brain.key");
            var context = "brain-store-key|" + brainId;
            if (File.Exists(path))
            {
                var existing = custody.Unwrap(brainId, context, File.ReadAllBytes(path));
                _cache[brainId] = existing;
                return Task.FromResult(existing);
            }

            if (Directory.EnumerateFiles(directory).Any(file => Path.GetExtension(file) is ".log" or ".snapshot"))
            { throw new CryptographicException("The brain key is missing; existing state must not be opened with a replacement key."); }
            var key = RandomNumberGenerator.GetBytes(32);
            var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(pending, custody.Wrap(brainId, context, key));
            try { File.Move(pending, path); }
            catch (IOException) when (File.Exists(path))
            {
                File.Delete(pending);
                var raced = custody.Unwrap(brainId, context, File.ReadAllBytes(path));
                _cache[brainId] = raced;
                return Task.FromResult(raced);
            }

            _cache[brainId] = key;
            return Task.FromResult(key);
        }
    }
}
