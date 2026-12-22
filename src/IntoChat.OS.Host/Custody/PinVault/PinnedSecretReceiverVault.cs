using System.Text;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed class PinnedSecretReceiverVault : ICredentialVault, IPinnedSecretStore
{
    public const int MaxSecretBytes = PinnedSecretRamStore.MaxSecretBytes;

    private readonly PinnedSecretRamStore _store = new();

    public event Action? StateChanged
    {
        add => _store.StateChanged += value;
        remove => _store.StateChanged -= value;
    }

    public CredentialVaultProvider Provider => CredentialVaultProvider.PinVault;

    public void StoreSecret(string entryName, ReadOnlySpan<byte> secretBytes) => _store.StoreSecret(entryName, secretBytes);

    public bool IsUnlockedInRam(string entryName) => _store.IsUnlockedInRam(entryName);

    public string[] GetUnlockedEntryNames() => _store.GetUnlockedEntryNames();

    public bool TryUseSecret<TResult>(string entryName, ReadOnlySpanFunc<byte, TResult> action, out TResult result)
        => _store.TryUseSecret(entryName, action, out result);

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

    public void ZeroizeEntry(string entryName) => _store.ZeroizeEntry(entryName);

    public void ZeroizeAll() => _store.ZeroizeAll();

    public void Dispose() => _store.Dispose();
}
