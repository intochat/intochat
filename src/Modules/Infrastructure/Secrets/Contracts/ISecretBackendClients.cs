namespace IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

/// <summary>A secret item returned by an Azure Key Vault client.</summary>
internal sealed record AzureKeyVaultSecretItem(string Name, string Value, IReadOnlyDictionary<string, string> Tags)
{
    /// <summary>Returns the secret name only; never prints the value.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// Thin asynchronous abstraction over <c>Azure.Security.KeyVault.Secrets.SecretClient</c>
/// so <c>AzureKeyVaultSecretStoreBackend</c> is unit-testable without live Azure connectivity.
/// </summary>
internal interface IAzureKeyVaultSecretClient
{
    /// <summary>Gets the secret with <paramref name="secretName"/>, or <see langword="null"/> if not found.</summary>
    ValueTask<AzureKeyVaultSecretItem?> GetSecretAsync(string secretName, CancellationToken cancellationToken = default);

    /// <summary>Creates or updates <paramref name="secretName"/> with <paramref name="value"/> and <paramref name="tags"/>.</summary>
    ValueTask SetSecretAsync(string secretName, string value, IDictionary<string, string> tags, CancellationToken cancellationToken = default);

    /// <summary>Deletes <paramref name="secretName"/>; returns <see langword="true"/> if it existed.</summary>
    ValueTask<bool> DeleteSecretAsync(string secretName, CancellationToken cancellationToken = default);

    /// <summary>Recovers a soft-deleted secret <paramref name="secretName"/> so a subsequent set succeeds during soft-delete retention.</summary>
    ValueTask RecoverDeletedSecretAsync(string secretName, CancellationToken cancellationToken = default);

    /// <summary>Lists all enabled secrets whose names start with <paramref name="namePrefix"/>.</summary>
    ValueTask<IReadOnlyList<AzureKeyVaultSecretItem>> ListSecretsByPrefixAsync(string namePrefix, CancellationToken cancellationToken = default);
}
