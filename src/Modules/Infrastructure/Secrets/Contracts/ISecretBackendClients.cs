namespace IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

internal sealed record AzureKeyVaultSecretItem(string Name, string Value, IReadOnlyDictionary<string, string> Tags)
{
    public override string ToString() => Name;
}

internal interface IAzureKeyVaultSecretClient
{
    ValueTask<AzureKeyVaultSecretItem?> GetSecretAsync(string secretName, CancellationToken cancellationToken = default);

    ValueTask SetSecretAsync(string secretName, string value, IDictionary<string, string> tags, CancellationToken cancellationToken = default);

    ValueTask<bool> DeleteSecretAsync(string secretName, CancellationToken cancellationToken = default);

    ValueTask RecoverDeletedSecretAsync(string secretName, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<AzureKeyVaultSecretItem>> ListSecretsByPrefixAsync(string namePrefix, CancellationToken cancellationToken = default);
}
