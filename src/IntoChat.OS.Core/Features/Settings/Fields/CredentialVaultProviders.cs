using DigitalBrain.UI;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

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
    public const string PinVaultConfigSection = "IntoChatOS:Secrets:PinVault";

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
        new(CredentialVaultProvider.PinVault,
            "PinVault (Hardware PIN)",
            PinVaultConfigSection,
            "pinvault://",
            "pinvault://<entry> — Rust pin-vault4 hardware-bound PIN vault unlocked into locked RAM via stdin."),
    ];

    public static CredentialVaultProviderInfo? Find(CredentialVaultProvider provider)
        => All.FirstOrDefault(entry => entry.Provider == provider);

    /// <summary>
    /// Attaches zero-secret <c>pin-vault status --json</c> (Schema v2 + v1) and live RAM unlock <see cref="StatusChip"/>
    /// badges to the Settings Vault page without ever reading or rendering secret values.
    /// </summary>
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
                "vault-pin-vault",
                "PinVault status",
                [
                    SettingRow(
                        "vault:pinvault:empty",
                        "No PIN-protected entries",
                        "Enroll an entry with 'pin-vault add <name> --stdin' and unlock via GUI or local-owner stdin.",
                        control: StatusChip(StatusKind.Idle, "Locked")),
                ],
                trailing: StatusChip(StatusKind.Idle, "Locked"),
                description: "Zero-secret status from pin-vault status --json (Schema v2) combined with live locked RAM state.");
        }

        var unlockedCount = entries.Count(static e => e.UnlockedInRam);
        var summaryKind = unlockedCount == entries.Length
            ? StatusKind.Done
            : unlockedCount > 0 ? StatusKind.Working : StatusKind.Idle;
        var summaryLabel = unlockedCount > 0
            ? $"Unlocked in RAM ({unlockedCount}/{entries.Length})"
            : $"Locked ({entries.Length})";

        var rows = new Node[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var baseReceiverDetail = entry.ReceiverPresent switch
            {
                true => "receiver_present: true — ready for stdin unlock into locked RAM.",
                false => "receiver_present: false — no receiver command configured.",
                null => "receiver_present: null — legacy entry without .meta sidecar.",
            };

            var metaSegments = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(entry.ReceiverTarget))
            {
                metaSegments.Add($"target: {entry.ReceiverTarget}");
            }

            if (!string.IsNullOrWhiteSpace(entry.Kind))
            {
                metaSegments.Add($"kind: {entry.Kind}");
            }

            if (entry.Tags is { Length: > 0 })
            {
                metaSegments.Add($"tags: {string.Join(", ", entry.Tags)}");
            }

            if (!string.IsNullOrWhiteSpace(entry.Description))
            {
                metaSegments.Add(entry.Description);
            }

            var fullDetail = metaSegments.Count > 0
                ? $"{baseReceiverDetail} ({string.Join(" · ", metaSegments)})"
                : baseReceiverDetail;

            var chips = new List<Node>(3)
            {
                StatusChip(
                    entry.UnlockedInRam ? StatusKind.Done : StatusKind.Idle,
                    entry.UnlockedInRam ? "Unlocked in RAM" : "Locked"),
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

            rows[i] = SettingRow(
                $"vault:pinvault:{entry.Name}",
                entry.Name,
                fullDetail,
                control: HStack(Space.Sm, [.. chips]));
        }

        return SettingsSection(
            "vault-pin-vault",
            "PinVault status",
            rows,
            trailing: StatusChip(summaryKind, summaryLabel),
            description: "Zero-secret status from pin-vault status --json (Schema v2) combined with live locked RAM state.");
    }
}
