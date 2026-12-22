namespace IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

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

public sealed record VaultItemSummary(string Id, string Title, string VaultName, string Category);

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

public sealed record PinVaultStatusSnapshot(
    int Version,
    PinVaultEntryMeta[] Entries,
    bool VaultExists = false,
    int EntryCount = 0,
    int LegacyCount = 0)
{
    public static PinVaultStatusSnapshot Empty { get; } = new(2, []);
}

public enum CredentialVaultProvider
{
    OnePasswordConnect = 0,
    Vaultwarden = 1,
    PinVault = 2,
}

public interface ICredentialVault
{
    CredentialVaultProvider Provider { get; }

    ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default);
}

public sealed record PinVaultAddEntrySpec(
    string EntryName,
    string ReceiverExecutable,
    IReadOnlyList<string> ReceiverArguments,
    string? Kind = null,
    string? Description = null,
    IReadOnlyList<string>? Tags = null,
    string? Expects = null,
    string? ReceiverTarget = null);

public sealed record PinVaultCommandResult(
    bool Succeeded,
    int ExitCode,
    string Summary);

public interface IPinVaultStatusReader
{
    void InvalidateCache();

    ValueTask<PinVaultStatusSnapshot> ReadAsync(CancellationToken ct = default, bool forceRefresh = false);
}

public interface IPinVaultProvisioner
{
    Task<PinVaultCommandResult> AddEntryFromBytesAsync(
        PinVaultAddEntrySpec spec,
        ReadOnlyMemory<byte> secretBytes,
        CancellationToken ct = default);

    Task<PinVaultCommandResult> MigrateLegacyEntriesAsync(string? entryName = null, CancellationToken ct = default);

    Task<PinVaultCommandResult> UnlockWithGuiAsync(string? entryName = null, CancellationToken ct = default);
}
