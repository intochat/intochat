using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SystemLifecycle.Screens;

/// <summary>
/// Declarative UI helper projecting live <see cref="SystemUpdateSnapshot"/> A/B partition health,
/// <c>dm-verity</c> Merkle root badge, TPM 2.0 PCR 7+11 attestation status, and streaming update controls
/// into <c>Settings -&gt; Devices / System Update</c> (#952, #969).
/// </summary>
public static class SystemUpdateSection
{
    public static string FormatSlotSummary(SystemUpdateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var active = snapshot.ActiveSlot == OsSlot.SlotB ? "Slot B" : "Slot A";
        var standby = snapshot.StandbySlot == OsSlot.SlotB ? "Slot B" : "Slot A";
        var shortVerity = snapshot.ActiveDmVerityRootHash.Length >= 12
            ? snapshot.ActiveDmVerityRootHash[..12]
            : snapshot.ActiveDmVerityRootHash;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"v{snapshot.CurrentVersion} (Epoch {snapshot.MinimumSecurityEpoch})  ·  {active} Active / {standby} Standby  ·  dm-verity {shortVerity}…");
    }

    public static Node RenderAttestationPills(SystemUpdateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var pills = new List<Node>
        {
            StatusPill(StatusKind.Done, "Verified dm-verity"),
            snapshot.Tpm2Pcr7And11Sealed
                ? new TagPill("TPM 2.0 PCR 7+11 Sealed", "accent", "shield-check")
                : new TagPill("Portable FIDO2 / Argon2id", "neutral", "key-round"),
            new TagPill(
                snapshot.ActiveSlot == OsSlot.SlotB ? "Slot B Active / Slot A Standby" : "Slot A Active / Slot B Standby",
                "neutral",
                "hard-drive"),
        };

        if (snapshot.Phase == SystemUpdatePhase.ReadyToReboot && !string.IsNullOrWhiteSpace(snapshot.StagedSlotVersion))
        {
            pills.Add(StatusPill(StatusKind.Working, $"v{snapshot.StagedSlotVersion} Staged (+3-0.efi)"));
        }
        else if (snapshot.AvailableRelease is { } rel)
        {
            pills.Add(new TagPill($"Update v{rel.Version} Available", "accent", "download"));
        }

        return HStack(Space.Sm, [.. pills]);
    }
}
