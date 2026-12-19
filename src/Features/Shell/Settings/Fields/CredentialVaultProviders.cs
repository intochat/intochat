using DigitalBrain.UI;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Fields;

internal sealed record CredentialVaultProviderInfo(
    CredentialVaultProvider Provider,
    string Title,
    string ConfigSection,
    string Scheme,
    string Detail);

internal static class CredentialVaultProviders
{
    public const string OnePasswordConfigSection = "IntoChatOS:Secrets:OnePassword";
    public const string VaultwardenConfigSection = "IntoChatOS:Secrets:Vaultwarden";
    public const string PinVaultConfigSection = "IntoChatOS:Secrets:PinVault";

    public static IReadOnlyList<CredentialVaultProviderInfo> All { get; } =
    [
        new(CredentialVaultProvider.OnePasswordConnect, "1Password Connect", OnePasswordConfigSection, "op://",
            "op://vault/item/field — a self-hosted Connect server. Keys: Host, Token."),
        new(CredentialVaultProvider.Vaultwarden, "Vaultwarden (Bitwarden)", VaultwardenConfigSection, "bw://",
            "bw://item/field with username, password, notes or a custom field. Keys: Host, ApiToken."),
        new(CredentialVaultProvider.PinVault, "PinVault (Hardware PIN)", PinVaultConfigSection, "pinvault://",
            "pinvault://<entry> — Rust pin-vault4 hardware-bound PIN vault unlocked into locked RAM via stdin."),
    ];

    public static CredentialVaultProviderInfo? Find(CredentialVaultProvider provider)
        => All.FirstOrDefault(entry => entry.Provider == provider);

    public static Node AttachPinVaultStatusChips(Node activeSlice, PinVaultStatusSnapshot? snapshot)
    {
        var section = BuildPinVaultStatusSection(snapshot);
        return activeSlice is SettingsPageNode page
            ? page with { Sections = [.. page.Sections, section] }
            : VStack(Space.Md, activeSlice, section);
    }

    internal static SettingsSectionNode BuildPinVaultStatusSection(PinVaultStatusSnapshot? snapshot)
    {
        var entries = snapshot?.Entries ?? [];
        if (entries.Length == 0)
        {
            return SettingsSection(
                "vault-pin-vault", "PinVault status",
                [SettingRow("vault:pinvault:empty", "No PIN-protected entries",
                    "Enroll an entry with 'pin-vault add <name> --stdin' and unlock via GUI or local-owner stdin.",
                    control: StatusChip(StatusKind.Idle, "Locked"))],
                trailing: StatusChip(StatusKind.Idle, "Locked"),
                description: "Zero-secret status from pin-vault status --json (Schema v2) combined with live locked RAM state.");
        }

        var unlockedCount = entries.Count(static e => e.UnlockedInRam);
        var summaryKind = unlockedCount == entries.Length ? StatusKind.Done : unlockedCount > 0 ? StatusKind.Working : StatusKind.Idle;
        var summaryLabel = unlockedCount > 0 ? $"Unlocked in RAM ({unlockedCount}/{entries.Length})" : $"Locked ({entries.Length})";
        var rows = entries.Select(BuildEntryRow).ToArray();
        return SettingsSection("vault-pin-vault", "PinVault status", rows,
            trailing: StatusChip(summaryKind, summaryLabel),
            description: "Zero-secret status from pin-vault status --json (Schema v2) combined with live locked RAM state.");
    }

    private static Node BuildEntryRow(PinVaultEntryStatus entry)
    {
        var detail = FormatEntryDetail(entry);
        var chips = new List<Node>(3)
        {
            StatusChip(entry.UnlockedInRam ? StatusKind.Done : StatusKind.Idle, entry.UnlockedInRam ? "Unlocked in RAM" : "Locked"),
            entry.ReceiverPresent switch
            {
                true => StatusChip(StatusKind.Done, "Receiver ready"),
                false => StatusChip(StatusKind.NeedsYou, "No receiver"),
                null => StatusChip(StatusKind.Idle, "Receiver unknown"),
            },
        };
        if (!string.IsNullOrWhiteSpace(entry.Format))
        {
            var isV4 = string.Equals(entry.Format, "pin-vault4", StringComparison.OrdinalIgnoreCase);
            chips.Add(StatusChip(isV4 ? StatusKind.Done : StatusKind.NeedsYou, entry.Format));
        }

        return SettingRow($"vault:pinvault:{entry.Name}", entry.Name, detail, control: HStack(Space.Sm, [.. chips]));
    }

    private static string FormatEntryDetail(PinVaultEntryStatus entry)
    {
        var baseDetail = entry.ReceiverPresent switch
        {
            true => "receiver_present: true — ready for stdin unlock into locked RAM.",
            false => "receiver_present: false — no receiver command configured.",
            null => "receiver_present: null — legacy entry without .meta sidecar.",
        };
        var meta = new List<string>(4);
        if (!string.IsNullOrWhiteSpace(entry.ReceiverTarget)) { meta.Add($"target: {entry.ReceiverTarget}"); }
        if (!string.IsNullOrWhiteSpace(entry.Kind)) { meta.Add($"kind: {entry.Kind}"); }
        if (entry.Tags is { Length: > 0 }) { meta.Add($"tags: {string.Join(", ", entry.Tags)}"); }
        if (!string.IsNullOrWhiteSpace(entry.Description)) { meta.Add(entry.Description); }
        return meta.Count > 0 ? $"{baseDetail} ({string.Join(" · ", meta)})" : baseDetail;
    }
}
