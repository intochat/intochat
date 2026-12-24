using IntoChat.Apps.Settings.Fields;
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

        var custodyPrompt = new SettingsCustomField(_ => VaultCustodyPromptView.Build(
            "Brain Vault & Secret Custody",
            "Credentials seal into encrypted storage and resolve only via secret:// or external vault references at execution time.",
            secretName: "BRAIN_VAULT_MASTER", isUnlocked: false, keyPrefix: "vault-custody-main"));

        var groups = new List<SettingsGroupModel>
        {
            new("vault-personal", "This brain", [
                new SettingsRowModel("vault:personal", "Personal encrypted vault", "Sealed in this brain. Apps only ever receive a secret:// reference, never the value.",
                    Control: _ => Kit.Button("Seal a secret", new Intent(IntentKind.OpenWindow, "os://window/secure"), ButtonVariant.Soft, Icons.KeyRound, "vault:seal", small: true)),
            ], Description: "The owner's vault: provider keys, custom tokens and anything a connection needs."),
            new("vault-providers", "External providers", [.. vaults.Select(ProviderRow)],
                Description: "A provider is a host-configured vault; references in provider keys and MCP servers resolve through it at use."),
        };

        var items = BuildAvailableVaultItems(vaults);
        if (items.Count > 0) { groups.Add(new SettingsGroupModel("vault-items", "Available items", items)); }
        return new SettingsPageModel(SectionId, "Vault & secrets", "Where this brain keeps the credentials it acts with.", groups, Leading: [custodyPrompt]);
    }

    private static List<SettingsRowModel> BuildAvailableVaultItems(IReadOnlyList<CredentialVaultStatus> vaults)
    {
        var items = new List<SettingsRowModel>();
        foreach (var vault in vaults.Where(static v => v.Items.Count > 0))
        {
            IReadOnlyList<string>[] itemTable = [.. vault.Items.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            items.Add(new SettingsRowModel($"vault:items:{vault.Scheme}", $"{vault.Title} items", $"{vault.Items.Count} item(s) this brain can reference.",
                Custom: new SettingsCustomField(_ => new DataTable($"{vault.Title} items", ["Item", "Vault", "Category"], itemTable))));
        }

        return items;
    }

    private static SettingsRowModel ProviderRow(CredentialVaultStatus vault) => new(
        $"vault:provider:{vault.Scheme}", vault.Title,
        vault.Connected ? $"{vault.Items.Count} item(s) reachable through {vault.Scheme}:// references." : $"Not linked. The host binds {vault.ConfigSection}:Host and a token.",
        Control: _ => StatusPill(vault.Connected ? StatusKind.Done : StatusKind.Idle, vault.Connected ? "Connected" : "Not linked"),
        Below: _ => new Text(vault.Detail) { Tone = "muted" });

    private static IReadOnlyList<CredentialVaultStatus> Unlinked()
        => [.. CredentialVaultProviders.All.Select(p => new CredentialVaultStatus(p.Scheme, p.Title, p.ConfigSection, p.Detail, Connected: false, []))];
}
