using System.Globalization;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Settings.Sections;

internal sealed class VaultSection : ISettingsSection
{
    public const string SectionId = "vault";
    public IReadOnlyList<string> Pages => [SectionId];

    public Node Render(string pageId, SettingsContext context) => SettingsPageRenderer.Render(Page(context), context);

    private static SettingsPageModel Page(SettingsContext context)
    {
        var state = context.App.Models;
        var vaults = state.ExternalVaults ?? Unlinked();
        var pinSnap = context.App.PinVaultSnapshot;
        var pinEntries = pinSnap?.Entries ?? [];
        var unlockedCount = pinEntries.Count(static e => e.UnlockedInRam);
        var isPinUnlocked = pinEntries.Length > 0 && unlockedCount == pinEntries.Length;

        var custodyPrompt = new SettingsCustomField(_ => VaultCustodyPromptView.Build(
            "Brain Vault & PIN Custody",
            "Credentials seal into encrypted storage and resolve only via secret:// or pinvault:// references at execution time.",
            secretName: "BRAIN_VAULT_MASTER", isUnlocked: isPinUnlocked, keyPrefix: "vault-custody-main"));

        var groups = new List<SettingsGroupModel>
        {
            BuildPersonalVaultGroup(pinSnap, pinEntries, unlockedCount),
            new("vault-providers", "External providers", [.. vaults.Select(ProviderRow)],
                Description: "A provider is a host-configured vault; references in provider keys and MCP servers resolve through it at use."),
        };

        var items = BuildAvailableVaultItems(vaults);
        if (items.Count > 0) { groups.Add(new SettingsGroupModel("vault-items", "Available items", items)); }
        return new SettingsPageModel(SectionId, "Vault & secrets", "Where this brain keeps the credentials it acts with.", groups, Leading: [custodyPrompt]);
    }

    private static SettingsGroupModel BuildPersonalVaultGroup(PinVaultStatusSnapshot? pinSnap, PinVaultEntryMeta[] pinEntries, int unlockedCount)
    {
        var legacyCount = pinSnap?.LegacyCount ?? 0;
        var v4Count = pinEntries.Count(static e => string.Equals(e.Format, "pin-vault4", StringComparison.OrdinalIgnoreCase));
        var actions = new List<Node> { Kit.Button("Unlock Vault (GUI)", new SettingsUnlockPinVaultGui(), ButtonVariant.Soft, Icons.KeyRound, "vault:pinvault:unlock-gui", small: true) };
        if (legacyCount > 0)
        {
            actions.Add(Kit.Button("Migrate Legacy Entries", new SettingsMigratePinVaultLegacy(), ButtonVariant.Primary, Icons.RefreshCw, "vault:pinvault:migrate-legacy", small: true));
        }

        var legacySuffix = legacyCount > 0 ? string.Create(CultureInfo.InvariantCulture, $" · {legacyCount} legacy entry(s) ready to migrate") : string.Empty;
        var summary = pinEntries.Length == 0
            ? (pinSnap is { VaultExists: true } ? "Vault initialized (Schema v2 · 0 entries)." : "Rust pin-vault4 hardware/PIN custody · zero plaintext on disk.")
            : string.Create(CultureInfo.InvariantCulture, $"Schema v{pinSnap?.Version ?? 2} · {v4Count}/{pinEntries.Length} pin-vault4 · {unlockedCount} unlocked in RAM{legacySuffix}");

        return new SettingsGroupModel("vault-personal", "This brain", [
            new SettingsRowModel("vault:personal", "Personal encrypted vault", "Sealed in this brain. Apps only ever receive a secret:// reference, never the value.",
                Control: _ => Kit.Button("Seal a secret", new Intent(IntentKind.OpenWindow, "os://window/secure"), ButtonVariant.Soft, Icons.KeyRound, "vault:seal", small: true)),
            new SettingsRowModel("vault:pinvault:controls", "PinVault (Rust pin-vault4)", summary,
                Control: _ => new ActionRowNode(actions, MaxVisible: 2, AutomationName: "PinVault actions")),
        ], Description: "The owner's vault: provider keys, custom tokens and anything a connection needs.");
    }

    private static List<SettingsRowModel> BuildAvailableVaultItems(IReadOnlyList<CredentialVaultStatus> vaults)
    {
        var items = new List<SettingsRowModel>();
        foreach (var vault in vaults.Where(static v => v.Items.Count > 0))
        {
            IReadOnlyList<string>[] itemTable = [.. vault.Items.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            items.Add(new SettingsRowModel($"vault:items:{vault.Provider}", $"{vault.Title} items", $"{vault.Items.Count} item(s) this brain can reference.",
                Custom: new SettingsCustomField(_ => new DataTable($"{vault.Title} items", ["Item", "Vault", "Category"], itemTable))));
        }

        return items;
    }

    private static SettingsRowModel ProviderRow(CredentialVaultStatus vault) => new(
        $"vault:provider:{vault.Provider}", vault.Title,
        vault.Connected ? $"{vault.Items.Count} item(s) reachable through {vault.Scheme} references." : $"Not linked. The host binds {vault.ConfigSection}:Host and a token.",
        Control: _ => StatusPill(vault.Connected ? StatusKind.Done : StatusKind.Idle, vault.Connected ? "Connected" : "Not linked"),
        Below: _ => new Text(vault.Detail) { Tone = "muted" });

    private static IReadOnlyList<CredentialVaultStatus> Unlinked()
        => [.. CredentialVaultProviders.All.Select(p => new CredentialVaultStatus(p.Provider, p.Title, p.ConfigSection, p.Scheme, p.Detail, Connected: false, []))];
}
