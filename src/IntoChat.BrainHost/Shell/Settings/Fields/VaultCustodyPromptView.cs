using IntoChat.UI;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Settings.Fields;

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
            : [HStack(Space.Sm)[new Badge(secretName, "neutral", Icons.KeyRound), MutedText("secret://••••••••")].ToNode()];
        var actions = BuildActions(prefix, isUnlocked, sealCommand, sealLabel, claimPinUri);
        var footer = actions.Count > 0 ? OverflowSafeActionRow(actions, maxVisible: 2, automationName: title ?? "Vault custody actions") : null;
        return new Card(title ?? "Vault custody", description ?? string.Empty, bodyNodes, Header: status, Footer: footer);
    }

    private static List<Node> BuildActions(string prefix, bool isUnlocked, Command? sealCommand, string sealLabel, string? claimPinUri)
    {
        var actions = new List<Node>();
        if (sealCommand is not null)
        {
            actions.Add(PrimaryButton(string.IsNullOrWhiteSpace(sealLabel) ? "Seal in vault" : sealLabel, Icons.KeyRound)
                .Key($"{prefix}-seal").Small().Sends(sealCommand).ToNode());
        }
        if (!isUnlocked && !string.IsNullOrWhiteSpace(claimPinUri))
        {
            actions.Add(SoftButton("Unlock PIN vault", Icons.KeyRound)
                .Key($"{prefix}-unlock").Small().WithIntent(IntentKind.OpenWindow, claimPinUri).ToNode());
        }
        return actions;
    }
}
