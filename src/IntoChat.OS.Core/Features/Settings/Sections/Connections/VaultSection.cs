using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>
/// Vault &amp; secrets: where this brain keeps the credentials it acts with — the personal brain vault, Rust <c>pin-vault4</c>
/// hardware/GUI PIN custody, and every external credential-vault provider the kernel can bind, linked or not.
/// </summary>
internal sealed class VaultSection : ISettingsSection
{
    public const string SectionId = "vault";

    public IReadOnlyList<string> Pages => [SectionId];

    public Node Render(string pageId, SettingsContext context)
        => SettingsPageRenderer.Render(Page(context), context);

    private static SettingsPageModel Page(SettingsContext context)
    {
        var state = context.App.Models;
        var vaults = state.ExternalVaults ?? Unlinked();
        var pinSnap = context.App.PinVaultSnapshot;
        var pinEntries = pinSnap?.Entries ?? [];
        var unlockedCount = pinEntries.Count(static e => e.UnlockedInRam);
        var isPinUnlocked = pinEntries.Length > 0 && unlockedCount == pinEntries.Length;
        var legacyCount = pinSnap?.LegacyCount ?? 0;
        var v4Count = pinEntries.Count(static e => string.Equals(e.Format, "pin-vault4", StringComparison.OrdinalIgnoreCase));

        var custodyPrompt = new SettingsCustomField(_ => VaultCustodyPrompt(
            "Brain Vault & PIN Custody",
            "Credentials seal into encrypted storage and resolve only via secret:// or pinvault:// references at execution time.",
            secretName: "BRAIN_VAULT_MASTER",
            isUnlocked: isPinUnlocked,
            keyPrefix: "vault-custody-main"));

        var pinVaultActions = new List<Node>
        {
            SoftButton("Unlock Vault (GUI)", Icons.KeyRound)
                .Key("vault:pinvault:unlock-gui")
                .Small()
                .Sends(new SettingsUnlockPinVaultGui())
                .ToNode(),
        };

        if (legacyCount > 0)
        {
            pinVaultActions.Add(
                PrimaryButton("Migrate Legacy Entries", Icons.RefreshCw)
                    .Key("vault:pinvault:migrate-legacy")
                    .Small()
                    .Sends(new SettingsMigratePinVaultLegacy())
                    .ToNode());
        }

        var legacySuffix = legacyCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $" · {legacyCount} legacy entry(s) ready to migrate")
            : string.Empty;
        var pinVaultFormatSummary = pinEntries.Length == 0
            ? (pinSnap is { VaultExists: true }
                ? "Vault initialized (Schema v2 · 0 entries)."
                : "Rust pin-vault4 hardware/PIN custody · zero plaintext on disk.")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Schema v{pinSnap?.Version ?? 2} · {v4Count}/{pinEntries.Length} pin-vault4 · {unlockedCount} unlocked in RAM{legacySuffix}");

        var personalRows = new List<SettingsRowModel>
        {
            new(
                "vault:personal",
                "Personal encrypted vault",
                "Sealed in this brain. Apps only ever receive a secret:// reference, never the value.",
                Control: _ => SoftButton("Seal a secret", Icons.KeyRound)
                    .Key("vault:seal")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, "os://window/secure")),
            new(
                "vault:pinvault:controls",
                "PinVault (Rust pin-vault4)",
                pinVaultFormatSummary,
                Control: _ => OverflowSafeActionRow(pinVaultActions, maxVisible: 2, automationName: "PinVault actions")),
        };

        var groups = new List<SettingsGroupModel>
        {
            new("vault-personal", "This brain", personalRows,
                Description: "The owner's vault: provider keys, custom tokens and anything a connection needs."),
            new("vault-providers", "External providers",
                [.. vaults.Select(ProviderRow)],
                Description: "A provider is a host-configured vault; references in provider keys and MCP servers resolve through it at use."),
        };

        var items = new List<SettingsRowModel>();
        foreach (var vault in vaults.Where(static v => v.Items.Count > 0))
        {
            IReadOnlyList<string>[] itemTable = [.. vault.Items.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            items.Add(new SettingsRowModel(
                $"vault:items:{vault.Provider}",
                $"{vault.Title} items",
                $"{vault.Items.Count} item(s) this brain can reference.",
                Custom: new SettingsCustomField(_ => Table($"{vault.Title} items", ["Item", "Vault", "Category"], itemTable))));
        }

        if (items.Count > 0)
        {
            groups.Add(new SettingsGroupModel("vault-items", "Available items", items));
        }

        return new SettingsPageModel(
            SectionId,
            "Vault & secrets",
            "Where this brain keeps the credentials it acts with.",
            groups,
            Leading: [custodyPrompt]);
    }

    private static SettingsRowModel ProviderRow(CredentialVaultStatus vault) => new(
        $"vault:provider:{vault.Provider}",
        vault.Title,
        vault.Connected
            ? $"{vault.Items.Count} item(s) reachable through {vault.Scheme} references."
            : $"Not linked. The host binds {vault.ConfigSection}:Host and a token.",
        Control: _ => StatusPill(vault.Connected ? StatusKind.Done : StatusKind.Idle, vault.Connected ? "Connected" : "Not linked"),
        Below: _ => MutedText(vault.Detail).ToNode());

    private static IReadOnlyList<CredentialVaultStatus> Unlinked()
        => [.. CredentialVaultProviders.All.Select(provider => new CredentialVaultStatus(
            provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, Connected: false, []))];
}
