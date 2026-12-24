namespace IntoChat.Modules.Infrastructure.Secrets.Contracts;

public readonly record struct VaultSecretRef
{
    public string Uri { get; }

    public VaultSecretRef(string uri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        Uri = uri.Trim();
    }

    public string Scheme
    {
        get
        {
            var idx = Uri.IndexOf("://", StringComparison.Ordinal);
            return idx > 0 ? Uri[..idx] : string.Empty;
        }
    }

    public override string ToString() => Uri;
}

public sealed record VaultItemSummary(string Id, string Title, string VaultName, string Category);

public interface ICredentialVault
{
    string Scheme { get; }

    ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default);
}
