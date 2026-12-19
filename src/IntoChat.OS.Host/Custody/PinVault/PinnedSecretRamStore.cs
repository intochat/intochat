using IntoChat.OS.Host.Custody.Ephemeral;

namespace IntoChat.OS.Host.Custody.PinVault;

public interface IPinnedSecretStore : IDisposable
{
    void StoreSecret(string entryName, ReadOnlySpan<byte> secretBytes);

    bool IsUnlockedInRam(string entryName);

    string[] GetUnlockedEntryNames();

    bool TryUseSecret<TResult>(string entryName, ReadOnlySpanFunc<byte, TResult> action, out TResult result);

    void ZeroizeEntry(string entryName);

    void ZeroizeAll();

    event Action? StateChanged;
}

public sealed class PinnedSecretRamStore : IPinnedSecretStore
{
    public const int MaxSecretBytes = 65536;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, PinnedSecretBuffer> _entries = new(StringComparer.Ordinal);
    private volatile bool _disposed;

    public PinnedSecretRamStore()
    {
        PinVaultZeroizationRegistry.Register(this);
    }

    public event Action? StateChanged;

    public void StoreSecret(string entryName, ReadOnlySpan<byte> secretBytes)
    {
        ValidateStoreArguments(entryName, secretBytes);
        var next = new PinnedSecretBuffer(secretBytes);
        PinnedSecretBuffer? previous = ReplaceLocked(entryName, next);
        if (previous is not null)
        {
            previous.Zeroize();
            previous.Dispose();
        }

        StateChanged?.Invoke();
    }

    private PinnedSecretBuffer? ReplaceLocked(string entryName, PinnedSecretBuffer next)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                next.Dispose();
                throw new ObjectDisposedException(nameof(PinnedSecretRamStore));
            }

            _entries.TryGetValue(entryName, out var previous);
            _entries[entryName] = next;
            return previous;
        }
    }

    private static void ValidateStoreArguments(string entryName, ReadOnlySpan<byte> secretBytes)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException("PinVault entry name must match [A-Za-z0-9._-]+ and not start with '.'.", nameof(entryName));
        }

        if (secretBytes.IsEmpty)
        {
            throw new ArgumentException("PinVault secret value cannot be empty.", nameof(secretBytes));
        }

        if (secretBytes.Length > MaxSecretBytes)
        {
            throw new ArgumentException($"PinVault secret value exceeds maximum {MaxSecretBytes} bytes.", nameof(secretBytes));
        }
    }

    public bool IsUnlockedInRam(string entryName)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            return false;
        }

        lock (_gate)
        {
            return !_disposed && _entries.TryGetValue(entryName, out var buffer) && !buffer.IsZeroized;
        }
    }

    public string[] GetUnlockedEntryNames()
    {
        lock (_gate)
        {
            if (_disposed || _entries.Count == 0)
            {
                return [];
            }

            var unlocked = new List<string>(_entries.Count);
            foreach (var (name, buffer) in _entries)
            {
                if (!buffer.IsZeroized)
                {
                    unlocked.Add(name);
                }
            }

            unlocked.Sort(StringComparer.Ordinal);
            return [.. unlocked];
        }
    }

    public bool TryUseSecret<TResult>(string entryName, ReadOnlySpanFunc<byte, TResult> action, out TResult result)
    {
        ArgumentNullException.ThrowIfNull(action);
        result = default!;
        if (!PinVaultEntryName.IsValid(entryName))
        {
            return false;
        }

        PinnedSecretBuffer? buffer;
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(entryName, out buffer) || buffer.IsZeroized)
            {
                return false;
            }
        }

        try
        {
            result = buffer.UseSecret(action);
            return true;
        }
        catch (ObjectDisposedException)
        {
            result = default!;
            return false;
        }
    }

    public void ZeroizeEntry(string entryName)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            return;
        }

        PinnedSecretBuffer? buffer = null;
        lock (_gate)
        {
            if (_entries.Remove(entryName, out var existing))
            {
                buffer = existing;
            }
        }

        if (buffer is not null)
        {
            buffer.Zeroize();
            buffer.Dispose();
            StateChanged?.Invoke();
        }
    }

    public void ZeroizeAll()
    {
        PinnedSecretBuffer[] buffers;
        lock (_gate)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            buffers = [.. _entries.Values];
            _entries.Clear();
        }

        foreach (var buffer in buffers)
        {
            buffer.Zeroize();
            buffer.Dispose();
        }

        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        PinnedSecretBuffer[] buffers;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            buffers = [.. _entries.Values];
            _entries.Clear();
        }

        foreach (var buffer in buffers)
        {
            buffer.Zeroize();
            buffer.Dispose();
        }
    }
}
