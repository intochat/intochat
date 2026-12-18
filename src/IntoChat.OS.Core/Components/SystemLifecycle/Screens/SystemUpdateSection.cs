using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SystemLifecycle.Screens;

/// <summary>
/// Declarative UI helper projecting live <see cref="SystemUpdateSnapshot"/> status into
/// <c>Settings -&gt; Updates</c>. Host OS users see plain-human copy (Version, Channel,
/// Auto-restart when idle, Check for updates, Restart to update); Sovereign OS attestation
/// badges (<c>dm-verity</c>, TPM 2.0 PCR 7+11, Slot A/B) are strictly gated to Sovereign OS.
/// </summary>
public static class SystemUpdateSection
{
    public static string FormatDesktopSummary(SystemUpdateSnapshot snapshot, string channel = "stable")
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var displayChannel = NormalizeChannelLabel(channel);

        if (snapshot.Phase == SystemUpdatePhase.ReadyToReboot && !string.IsNullOrWhiteSpace(snapshot.StagedSlotVersion))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Version {snapshot.CurrentVersion}  ·  {displayChannel}  ·  Update {snapshot.StagedSlotVersion} ready to install");
        }

        if (snapshot.AvailableRelease is { } rel)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Version {snapshot.CurrentVersion}  ·  {displayChannel}  ·  Update {rel.Version} available");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Version {snapshot.CurrentVersion}  ·  {displayChannel}  ·  Up to date");
    }

    public static Node RenderDesktopStatusPills(
        SystemUpdateSnapshot snapshot,
        string channel = "stable",
        bool autoRestartWhenIdle = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var pills = new List<Node>
        {
            new TagPill($"Version {snapshot.CurrentVersion}", "neutral", "info"),
            new TagPill($"Channel: {NormalizeChannelLabel(channel)}", "neutral", "git-branch"),
            new TagPill(
                autoRestartWhenIdle ? "Auto-restart when idle: On" : "Auto-restart when idle: Off",
                autoRestartWhenIdle ? "accent" : "neutral",
                "clock"),
        };

        if (snapshot.Phase == SystemUpdatePhase.ReadyToReboot && !string.IsNullOrWhiteSpace(snapshot.StagedSlotVersion))
        {
            pills.Add(StatusPill(StatusKind.Working, $"Update {snapshot.StagedSlotVersion} ready · Restart to update"));
        }
        else if (snapshot.AvailableRelease is { } rel)
        {
            pills.Add(new TagPill($"Update {rel.Version} available", "accent", "download"));
        }
        else
        {
            pills.Add(StatusPill(StatusKind.Done, "Up to date"));
        }

        return HStack(Space.Sm, [.. pills]);
    }

    /// <summary>
    /// Renders the appropriate update status pills for the current OS topology:
    /// plain-human desktop copy on Host OS, or <c>dm-verity</c>/Slot A/B attestation on Sovereign OS.
    /// </summary>
    public static Node RenderStatusPills(
        SystemUpdateSnapshot snapshot,
        bool isSovereignOs,
        string channel = "stable",
        bool autoRestartWhenIdle = false)
        => isSovereignOs
            ? RenderAttestationPills(snapshot)
            : RenderDesktopStatusPills(snapshot, channel, autoRestartWhenIdle);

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

    private static string NormalizeChannelLabel(string? channel)
        => string.Equals(channel?.Trim(), "beta", StringComparison.OrdinalIgnoreCase) ? "Beta" : "Stable";
}
