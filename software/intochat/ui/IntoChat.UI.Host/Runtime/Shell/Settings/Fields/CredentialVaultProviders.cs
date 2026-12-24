namespace IntoChat.Apps.Settings.Fields;

internal sealed record CredentialVaultProviderInfo(
    string Scheme,
    string Title,
    string ConfigSection,
    string Detail);

internal static class CredentialVaultProviders
{
    public const string OnePasswordConfigSection = "IntoChatOS:Secrets:OnePassword";
    public const string VaultwardenConfigSection = "IntoChatOS:Secrets:Vaultwarden";
    public const string PinVaultConfigSection = "IntoChatOS:Secrets:PinVault";

    public static IReadOnlyList<CredentialVaultProviderInfo> All { get; } =
    [
        new("op", "1Password Connect", OnePasswordConfigSection,
            "op://vault/item/field — a self-hosted Connect server. Keys: Host, Token."),
        new("bw", "Vaultwarden (Bitwarden)", VaultwardenConfigSection,
            "bw://item/field with username, password, notes or a custom field. Keys: Host, ApiToken."),
        new("pinvault", "PinVault (Hardware PIN)", PinVaultConfigSection,
            "pinvault://<entry> — Rust pin-vault4 hardware-bound PIN vault unlocked into locked RAM via stdin."),
    ];
}
