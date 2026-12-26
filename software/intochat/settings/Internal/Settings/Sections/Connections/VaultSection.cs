using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Connections;

internal sealed class VaultSection : ISettingsSection
{
    public const string SectionId = "vault";
    public IReadOnlyList<string> Pages => [SectionId];

    public Node Render(string pageId, SettingsContext context) => SettingsPageRenderer.Render(Page(), context);

    private static SettingsPageModel Page()
    {
        var custodyPrompt = new SettingsCustomField(_ => VaultCustodyPromptView.Build(
            "Brain Vault & Secret Custody",
            "Credentials seal into encrypted storage and resolve only via secret:// references at execution time.",
            secretName: "BRAIN_VAULT_MASTER", isUnlocked: false, keyPrefix: "vault-custody-main"));

        List<SettingsGroupModel> groups =
        [
            new("vault-personal", "This brain", [
                new SettingsRowModel("vault:personal", "Personal encrypted vault", "Sealed in this brain. Apps only ever receive a secret:// reference, never the value.",
                    Control: _ => Kit.Button("Seal a secret", new Intent(IntentKind.OpenWindow, "os://window/secure"), ButtonVariant.Soft, Icons.KeyRound, "vault:seal", small: true)),
            ], Description: "The owner's vault: provider keys, custom tokens and anything a connection needs."),
        ];

        return new SettingsPageModel(SectionId, "Vault & secrets", "Where this brain keeps the credentials it acts with.", groups, Leading: [custodyPrompt]);
    }
}
