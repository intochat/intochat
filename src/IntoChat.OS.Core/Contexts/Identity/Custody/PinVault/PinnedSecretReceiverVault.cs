using System.Text;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Process-wide weak-reference registry of active <see cref="PinnedSecretReceiverVault"/> instances so
/// suspend-to-idle (<c>SuspendSecurityCoordinator</c>) and USB-yank (<c>UsbYankEmergencyKillSwitch</c>)
/// synchronously zeroize every unlocked PinVault RAM buffer without retaining disposed instances.
/// </summary>
internal static class PinVaultZeroizationRegistry
{
    private sealed class Bucket
    {
        public readonly Lock Gate = new();
        public readonly List<WeakReference<PinnedSecretReceiverVault>> Active = [];
    }

    private static readonly Bucket Global = new();
    private static readonly AsyncLocal<Bucket?> ScopedBucket = new();

    public static IDisposable EnterIsolatedTestScope()
    {
        var previous = ScopedBucket.Value;
        var next = new Bucket();
        ScopedBucket.Value = next;
        return new ScopeRestore(previous);
    }

    public static void Register(PinnedSecretReceiverVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        var bucket = ScopedBucket.Value ?? Global;
        lock (bucket.Gate)
        {
            PruneLocked(bucket.Active);
            bucket.Active.Add(new WeakReference<PinnedSecretReceiverVault>(vault));
        }
    }

    public static void ZeroizeAllActive()
    {
        var bucket = ScopedBucket.Value ?? Global;
        List<PinnedSecretReceiverVault> snapshot;
        lock (bucket.Gate)
        {
            snapshot = new List<PinnedSecretReceiverVault>(bucket.Active.Count);
            for (var i = bucket.Active.Count - 1; i >= 0; i--)
            {
                if (bucket.Active[i].TryGetTarget(out var vault))
                {
                    snapshot.Add(vault);
                }
                else
                {
                    bucket.Active.RemoveAt(i);
                }
            }
        }

        foreach (var vault in snapshot)
        {
            vault.ZeroizeAll();
        }
    }

    private static void PruneLocked(List<WeakReference<PinnedSecretReceiverVault>> active)
    {
        for (var i = active.Count - 1; i >= 0; i--)
        {
            if (!active[i].TryGetTarget(out _))
            {
                active.RemoveAt(i);
            }
        }
    }

    private sealed class ScopeRestore(Bucket? previous) : IDisposable
    {
        public void Dispose() => ScopedBucket.Value = previous;
    }
}

/// <summary>
/// <see cref="ICredentialVault"/> (<see cref="CredentialVaultProvider.PinVault"/>) backed exclusively by
/// locked, non-dumpable <see cref="PinnedSecretBuffer"/> pages (<c>mlock</c>/<c>MADV_DONTDUMP</c> on Linux,
/// <c>VirtualLock</c> on Windows). Secrets arrive only via <see cref="StoreSecret"/> from the local-owner
/// <c>intochat-pin-receiver</c> pipe/UDS and are wiped synchronously on suspend or USB-yank.
/// </summary>
public sealed class PinnedSecretReceiverVault : ICredentialVault, IDisposable
{
    public const int MaxSecretBytes = 65536;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, PinnedSecretBuffer> _entries = new(StringComparer.Ordinal);
    private volatile bool _disposed;

    public PinnedSecretReceiverVault()
    {
        PinVaultZeroizationRegistry.Register(this);
    }

    public event Action? StateChanged;

    public CredentialVaultProvider Provider => CredentialVaultProvider.PinVault;

    public void StoreSecret(string entryName, ReadOnlySpan<byte> secretBytes)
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

        var next = new PinnedSecretBuffer(secretBytes);
        PinnedSecretBuffer? previous = null;
        lock (_gate)
        {
            if (_disposed)
            {
                next.Dispose();
                throw new ObjectDisposedException(nameof(PinnedSecretReceiverVault));
            }

            if (_entries.TryGetValue(entryName, out var existing))
            {
                previous = existing;
            }

            _entries[entryName] = next;
        }

        if (previous is not null)
        {
            previous.Zeroize();
            previous.Dispose();
        }

        StateChanged?.Invoke();
    }

    public bool IsUnlockedInRam(string entryName)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            return false;
        }

        lock (_gate)
        {
            return !_disposed
                && _entries.TryGetValue(entryName, out var buffer)
                && !buffer.IsZeroized;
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

    public ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!reference.TryParsePinVault(out var entryName))
        {
            throw new ArgumentException($"Unsupported secret reference '{reference}'. Expected 'pinvault://<entry-name>'.", nameof(reference));
        }

        return TryUseSecret(entryName, static span => Encoding.UTF8.GetString(span), out var value)
            ? ValueTask.FromResult<string?>(value)
            : ValueTask.FromResult<string?>(null);
    }

    public ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(vaultName)
            && !string.Equals(vaultName.Trim(), "pin-vault", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.FromResult<IReadOnlyList<VaultItemSummary>>([]);
        }

        var unlocked = GetUnlockedEntryNames();
        var items = new VaultItemSummary[unlocked.Length];
        for (var i = 0; i < unlocked.Length; i++)
        {
            var name = unlocked[i];
            items[i] = new VaultItemSummary(name, name, "pin-vault", "Unlocked in RAM");
        }

        return ValueTask.FromResult<IReadOnlyList<VaultItemSummary>>(items);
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
