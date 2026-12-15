using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Apps.Settings.Fields;

/// <summary>One external credential-vault provider Settings can show, whether or not a client for it is registered.</summary>
internal sealed record CredentialVaultProviderInfo(
    CredentialVaultProvider Provider,
    string Title,
    string ConfigSection,
    string Scheme,
    string Detail);

/// <summary>
/// The external vaults a person can link, with the exact configuration keys the kernel binds. The kernel registers a
/// provider only when its Host is configured, so Settings lists the whole set and says which of them are live: a page
/// that asked the container for what exists could only ever show the half that already works.
/// </summary>
internal static class CredentialVaultProviders
{
    public const string OnePasswordConfigSection = "IntoChatOS:Secrets:OnePassword";
    public const string VaultwardenConfigSection = "IntoChatOS:Secrets:Vaultwarden";

    public static IReadOnlyList<CredentialVaultProviderInfo> All { get; } =
    [
        new(CredentialVaultProvider.OnePasswordConnect,
            "1Password Connect",
            OnePasswordConfigSection,
            "op://",
            "op://vault/item/field — a self-hosted Connect server. Keys: Host, Token."),
        new(CredentialVaultProvider.Vaultwarden,
            "Vaultwarden (Bitwarden)",
            VaultwardenConfigSection,
            "bw://",
            "bw://item/field with username, password, notes or a custom field. Keys: Host, ApiToken."),
    ];

    public static CredentialVaultProviderInfo? Find(CredentialVaultProvider provider)
        => All.FirstOrDefault(entry => entry.Provider == provider);
}
