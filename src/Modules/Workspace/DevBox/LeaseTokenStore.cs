using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class LeaseTokenStore(ISecretSealer? sealer = null, string? sealedStateDir = null) : IDisposable
{
    private readonly string? _sealedStateDir = string.IsNullOrWhiteSpace(sealedStateDir) ? null : Path.GetFullPath(sealedStateDir);
    private readonly ConcurrentDictionary<(string Holder, string SlotId), Entry> _entries = new();

    private sealed record Entry(SealedSecret? Sealed, PinnedSecretBuffer? Pinned) : IDisposable
    {
        public void Dispose() => Pinned?.Dispose();
    }

    public void Store(string holder, string slotId, string leaseToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(holder);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseToken);
        var key = (holder, slotId);
        var bytes = Encoding.UTF8.GetBytes(leaseToken);
        try
        {
            var sealedSecret = sealer?.Seal($"slot-lease:{holder}:{slotId}", leaseToken);
            var pinned = sealedSecret is null ? new PinnedSecretBuffer(bytes) : null;
            if (_entries.TryRemove(key, out var previous)) { previous.Dispose(); }
            _entries[key] = new Entry(sealedSecret, pinned);
            if (sealedSecret is not null && _sealedStateDir is not null) { PersistSealedEntry(holder, slotId, sealedSecret); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public bool TryOpen(string holder, string slotId, out string leaseToken)
    {
        leaseToken = string.Empty;
        var key = (holder, slotId);
        if (!_entries.TryGetValue(key, out var entry))
        {
            if (sealer is not null && _sealedStateDir is not null && TryLoadPersistedSealed(holder, slotId, out var loaded))
            {
                entry = new Entry(loaded, null);
                _entries[key] = entry;
            }
            else { return false; }
        }
        if (entry.Sealed is not null && sealer is not null)
        {
            leaseToken = sealer.Open(entry.Sealed);
            return !string.IsNullOrWhiteSpace(leaseToken);
        }
        if (entry.Pinned is not null && !entry.Pinned.IsZeroized)
        {
            leaseToken = entry.Pinned.UseSecret(static span => Encoding.UTF8.GetString(span));
            return !string.IsNullOrWhiteSpace(leaseToken);
        }
        return false;
    }

    public void Remove(string holder, string slotId)
    {
        if (_entries.TryRemove((holder, slotId), out var removed)) { removed.Dispose(); }
        if (_sealedStateDir is not null)
        {
            var path = SealedFilePath(holder, slotId);
            if (File.Exists(path)) { File.Delete(path); }
        }
    }

    private void PersistSealedEntry(string holder, string slotId, SealedSecret secret)
    {
        Directory.CreateDirectory(_sealedStateDir!);
        File.WriteAllText(SealedFilePath(holder, slotId), JsonSerializer.Serialize(secret, WorkspaceJsonContext.Default.SealedSecret));
    }

    private bool TryLoadPersistedSealed(string holder, string slotId, out SealedSecret secret)
    {
        secret = null!;
        var path = SealedFilePath(holder, slotId);
        if (!File.Exists(path)) { return false; }
        try
        {
            var parsed = JsonSerializer.Deserialize(File.ReadAllText(path), WorkspaceJsonContext.Default.SealedSecret);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.KeyId) || string.IsNullOrWhiteSpace(parsed.Cipher)) { return false; }
            secret = parsed;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return false; }
    }

    private string SealedFilePath(string holder, string slotId)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{holder}\0{slotId}")));
        return Path.Combine(_sealedStateDir!, $"{digest}.sealed.json");
    }

    public void Dispose()
    {
        foreach (var kv in _entries.ToArray())
        {
            if (_entries.TryRemove(kv.Key, out var entry)) { entry.Dispose(); }
        }
    }
}
