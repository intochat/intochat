using System.Globalization;
using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.ComputeFabric.Screens;

/// <summary>
/// Declarative UI helper projecting live <see cref="ComputeFabricSnapshot"/> RTX/Vulkan/NPU telemetry
/// (VRAM bar, Watts, Temp °C, <c>D3cold</c> sleep badge), NVIDIA PAIR 6-digit PIN pairing cards,
/// and Sovereign Mesh GPU lending status pills into <c>Settings -&gt; Devices</c>.
/// </summary>
public static class ComputeFabricScreenSection
{
    public static string FormatVramAndThermalSummary(ThermalBatterySnapshot telemetry)
    {
        ArgumentNullException.ThrowIfNull(telemetry);
        if (telemetry.IsSleepingD3Cold)
        {
            return $"{telemetry.GpuName}  ·  Sleeping (D3cold 0W battery save)";
        }

        var vramPart = telemetry.TotalVramBytes > 0
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{telemetry.UsedVramBytes / (1024.0 * 1024 * 1024):0.1} / {telemetry.TotalVramBytes / (1024.0 * 1024 * 1024):0.1} GiB VRAM")
            : "Unified memory";
        var tempPart = telemetry.TemperatureCelsius > 0
            ? string.Create(CultureInfo.InvariantCulture, $"  ·  {telemetry.TemperatureCelsius}°C")
            : string.Empty;
        var powerPart = telemetry.PowerDrawWatts > 0
            ? string.Create(CultureInfo.InvariantCulture, $"  ·  {telemetry.PowerDrawWatts:0.0}W")
            : string.Empty;
        var batPart = telemetry.BatteryPercent is { } pct
            ? string.Create(CultureInfo.InvariantCulture, $"  ·  Battery {pct}% ({(telemetry.OnAcPower ? "AC" : "Unplugged")})")
            : "  ·  AC Power";

        return $"{telemetry.GpuName}  ·  {vramPart}{tempPart}{powerPart}{batPart}";
    }

    public static Node RenderTelemetryBadges(ComputeFabricSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var t = snapshot.Telemetry;
        var pills = new List<Node>
        {
            t.IsSleepingD3Cold
                ? StatusPill(StatusKind.Idle, "D3cold Sleep")
                : StatusPill(StatusKind.Done, t.GpuName),
        };

        if (snapshot.OwnerVoiceCallActive)
        {
            pills.Add(new TagPill("Ino Voice Active (P0 Preemption)", "accent", "mic"));
        }
        else if (snapshot.ExternalLendingAdmitted)
        {
            pills.Add(new TagPill("External Lending Ready", "neutral", "cpu"));
        }
        else if (!string.IsNullOrWhiteSpace(snapshot.LendingPauseReason))
        {
            pills.Add(new TagPill(snapshot.LendingPauseReason, "neutral", "shield"));
        }

        if (snapshot.LastVerifiedEnclaveReceipt is { } tee)
        {
            pills.Add(new TagPill($"TEE Verified ({tee.CpuTeeKind} + {tee.GpuTeeKind})", "accent", "shield-check"));
        }

        return HStack(Space.Sm, [.. pills]);
    }

    public static Node RenderEnclaveAttestationProofCard(VerifiedEnclaveAttestationReceipt? receipt)
    {
        if (receipt is null)
        {
            return Card("Confidential Cloud TEE Attestation")[
                Text("Tier 0 (On-Device) and Tier 1 (Personal NVIDIA PAIR / Mesh) run locally at $0. When Tier 2 Confidential Cloud is used, its AMD SEV-SNP / Intel TDX + NVIDIA CC hardware silicon quote appears here.")];
        }

        var shortVerity = receipt.DmVerityRootHash.Length >= 16
            ? $"{receipt.DmVerityRootHash[..16]}…"
            : receipt.DmVerityRootHash;
        var shortLaunch = receipt.LaunchMeasurementHex.Length >= 16
            ? $"{receipt.LaunchMeasurementHex[..16]}…"
            : receipt.LaunchMeasurementHex;

        return Card("Confidential Cloud TEE Attestation")[
            VStack(
                Space.Xs,
                HStack(
                    Space.Sm,
                    StatusPill(StatusKind.Done, "Operator Blind · Silicon Verified"),
                    new TagPill($"{receipt.CpuTeeKind} + {receipt.GpuTeeKind}", "accent", "shield-check")),
                Text($"UKI dm-verity root: {shortVerity}  ·  Launch digest: {shortLaunch}  ·  Verified {receipt.VerifiedAtUtc:HH:mm:ss} UTC"),
                Text(receipt.RawQuoteSummaryJson))];
    }
}
