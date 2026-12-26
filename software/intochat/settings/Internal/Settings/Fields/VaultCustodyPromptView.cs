using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.UIWirePrimitives;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Fields;

internal static class VaultCustodyPromptView
{
    public static Node Build(
        string title,
        string description,
        string? secretName = null,
        bool isUnlocked = false,
        Command? sealCommand = null,
        string sealLabel = "Seal in vault",
        string? claimPinUri = "os://window/secure",
        string keyPrefix = "vault-custody")
    {
        var prefix = string.IsNullOrWhiteSpace(keyPrefix) ? "vault-custody" : keyPrefix.Trim();
        var status = StatusPill(isUnlocked ? StatusKind.Done : StatusKind.NeedsYou, isUnlocked ? "PIN vault unlocked" : "PIN vault sealed");
        List<Node> bodyNodes = string.IsNullOrWhiteSpace(secretName)
            ? []
            : [HStack(Space.Sm, new Badge(secretName, "neutral", Icons.KeyRound), new Text("secret://••••••••") { Tone = "muted" })];
        var actions = BuildActions(prefix, isUnlocked, sealCommand, sealLabel, claimPinUri);
        var footer = actions.Count > 0 ? new ActionRowNode(actions, MaxVisible: 2, AutomationName: title ?? "Vault custody actions") : null;
        return new Card(title ?? "Vault custody", description ?? string.Empty, bodyNodes, Header: status, Footer: footer);
    }

    private static List<Node> BuildActions(string prefix, bool isUnlocked, Command? sealCommand, string sealLabel, string? claimPinUri)
    {
        var actions = new List<Node>();
        if (sealCommand is not null)
        {
            actions.Add(Kit.Button(string.IsNullOrWhiteSpace(sealLabel) ? "Seal in vault" : sealLabel, sealCommand, ButtonVariant.Primary, Icons.KeyRound, $"{prefix}-seal", small: true));
        }
        if (!isUnlocked && !string.IsNullOrWhiteSpace(claimPinUri))
        {
            actions.Add(Kit.Button("Unlock PIN vault", new Intent(IntentKind.OpenWindow, claimPinUri), ButtonVariant.Soft, Icons.KeyRound, $"{prefix}-unlock", small: true));
        }
        return actions;
    }
}
