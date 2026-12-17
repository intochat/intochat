namespace IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

/// <summary>
/// A non-secret pointer to a credential stored in an external or local vault (e.g. <c>op://IntoChat/Anthropic/api-key</c>).
/// Safe to store in configuration, logs, and agent tool parameters without exposing plaintext secrets.
/// </summary>
public readonly record struct VaultSecretRef
{
    public string Uri { get; }

    public VaultSecretRef(string uri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        Uri = uri.Trim();
    }

    /// <summary>The URI scheme (e.g. <c>op</c>, <c>local</c>), or empty if no scheme separator is present.</summary>
    public string Scheme
    {
        get
        {
            var idx = Uri.IndexOf("://", StringComparison.Ordinal);
            return idx > 0 ? Uri[..idx] : string.Empty;
        }
    }

    /// <summary>
    /// Parses a 1Password secret reference of the form <c>op://vault/item/field</c>
    /// or <c>op://vault/item/section/field</c>.
    /// </summary>
    public bool TryParseOnePassword(out string vault, out string item, out string field)
    {
        vault = string.Empty;
        item = string.Empty;
        field = string.Empty;

        if (!Uri.StartsWith("op://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = Uri[5..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return false;
        }

        vault = parts[0];
        item = parts[1];
        field = parts[^1];
        return true;
    }

    /// <summary>
    /// Parses a Vaultwarden / Bitwarden secret reference of the form <c>bw://item/field</c>
    /// (e.g. <c>bw://Muncly CRM/pat</c> or <c>bw://Muncly CRM/password</c>).
    /// </summary>
    public bool TryParseBitwarden(out string item, out string field)
    {
        item = string.Empty;
        field = string.Empty;

        if (!Uri.StartsWith("bw://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = Uri[5..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        item = parts[0];
        field = parts[^1];
        return true;
    }

    /// <summary>
    /// Parses a human-presence <c>pin-vault</c> secret reference of the form <c>pinvault://entry-name</c>
    /// matching the valid <c>pin-vault</c> entry name pattern <c>[A-Za-z0-9._-]+</c>.
    /// </summary>
    public bool TryParsePinVault(out string entryName)
    {
        entryName = string.Empty;
        if (!Uri.StartsWith("pinvault://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidate = Uri["pinvault://".Length..].Trim();
        if (candidate.Length == 0)
        {
            return false;
        }

        foreach (var ch in candidate)
        {
            var valid = (ch is >= 'A' and <= 'Z')
                || (ch is >= 'a' and <= 'z')
                || (ch is >= '0' and <= '9')
                || ch is '.' or '_' or '-';
            if (!valid)
            {
                return false;
            }
        }

        entryName = candidate;
        return true;
    }

    public override string ToString() => Uri;
}

/// <summary>Metadata for an item in a credential vault. Never carries plaintext secret values.</summary>
public sealed record VaultItemSummary(string Id, string Title, string VaultName, string Category);

/// <summary>Zero-secret entry metadata emitted by <c>pin-vault status --json</c> (Rust Schema v2 + v1 compatible).</summary>
public sealed record PinVaultEntryMeta(
    string Name,
    bool? ReceiverPresent,
    bool UnlockedInRam = false,
    string? Format = null,
    string? ReceiverCommand = null,
    string? Kind = null,
    string? Description = null,
    string[]? Tags = null,
    string? Expects = null,
    string? ReceiverTarget = null);

/// <summary>Zero-secret vault snapshot matching <c>pin-vault status --json</c> without prompting for a PIN or unwrapping ciphertext.</summary>
public sealed record PinVaultStatusSnapshot(
    int Version,
    PinVaultEntryMeta[] Entries,
    bool VaultExists = false,
    int EntryCount = 0,
    int LegacyCount = 0)
{
    public static PinVaultStatusSnapshot Empty { get; } = new(2, []);
}

/// <summary>The external credential vault a <see cref="ICredentialVault"/> speaks to. A reference's scheme is the
/// provider's own (<c>op://</c> for 1Password Connect, <c>bw://</c> for Vaultwarden, <c>pinvault://</c> for human-presence PinVault).</summary>
public enum CredentialVaultProvider
{
    OnePasswordConnect = 0,
    Vaultwarden = 1,
    PinVault = 2,
}

/// <summary>
/// Unified domain port for resolving human-managed credentials by <see cref="SecretRef"/>
/// and browsing vault metadata without duplicating plaintext secrets into OS state.
/// </summary>
public interface ICredentialVault
{
    /// <summary>Which vault this implementation reads, so a person can tell one connection from another.</summary>
    CredentialVaultProvider Provider { get; }

    /// <summary>Resolves the plaintext value for <paramref name="reference"/>, or <see langword="null"/> if not found.</summary>
    ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default);

    /// <summary>Lists item metadata in the given vault (or all accessible vaults when <paramref name="vaultName"/> is null).</summary>
    ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default);
}
