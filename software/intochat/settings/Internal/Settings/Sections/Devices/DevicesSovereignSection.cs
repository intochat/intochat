using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.UI;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Devices;

internal static class DevicesSovereignSection
{
    internal static SettingsGroupModel BuildSovereignSystemUpdateGroup(DevicesSettingsState state)
    {
        var snap = state.SystemUpdate;
        var rows = new List<SettingsRowModel>();
        if (snap is not null)
        {
            rows.Add(new SettingsRowModel("devices:system-update-status", "Sovereign OS A/B Partition & dm-verity Attestation",
                FormatSlotSummary(snap)) { Below = _ => RenderAttestationPills(snap) });
        }

        rows.Add(new SettingsRowModel("devices:system-update-actions", "Atomic System Update & Hardware Self-Test",
            state.SiliconSelfTest is { } st
                ? $"Silicon self-test: {st.PanelRefreshRateHz}Hz · D3cold {(st.D3ColdIdleEntryVerified ? "verified" : "off")} · Open WAN TCP ports: {st.OpenWanTcpPortsCount}"
                : "Ed25519 + dm-verity inactive-slot updates and read-only RTX/PipeWire/TPM2 self-test.") { Below = _ => new ActionRowNode([
                Kit.Button("Check for Updates", new SettingsCheckSystemUpdate(), ButtonVariant.Soft, "refresh-cw", "settings:system-update:check", small: true),
                .. snap?.AvailableRelease is not null && snap.Phase != HostSystemUpdatePhase.ReadyToReboot
                    ? [Kit.Button($"Stage Update v{snap.AvailableRelease.Version}", new SettingsStageSystemUpdate(), ButtonVariant.Primary, "download", "settings:system-update:stage", small: true)]
                    : Array.Empty<Node>(),
                .. snap?.Phase == HostSystemUpdatePhase.ReadyToReboot
                    ? [Kit.Button("Reboot to Apply Update (3s)", new SettingsRebootIntoUpdate(), ButtonVariant.Primary, "power", "settings:system-update:reboot", small: true)]
                    : Array.Empty<Node>(),
                Kit.Button("Run Hardware & Security Self-Test", new SettingsRunSiliconSelfTest(), ButtonVariant.Soft, "shield-check", "settings:system-update:selftest", small: true),
            ], MaxVisible: 3, AutomationName: "System update actions") });

        return new SettingsGroupModel("sovereign-system-update", "Sovereign OS System Update", rows);
    }

    internal static SettingsGroupModel BuildSovereignMeshAndCloudVfsGroup(DevicesSettingsState state)
    {
        var tunnel = state.MeshTunnelStatus;
        var peers = state.MeshStatus?.Peers ?? [];
        var summary = tunnel?.ActiveMode switch
        {
            HostMeshTunnelMode.UserspaceWireGuard => $"Userspace WireGuard ({tunnel.ActiveSocks5ProxyUri ?? "wg-socks"}) · {peers.Length} peer(s)",
            HostMeshTunnelMode.DirectTls7443 => $"Direct :7443 TLS 1.3 mTLS · {peers.Length} peer(s)",
            HostMeshTunnelMode.BlindRelayFallback => $"BlindMeshRelay UDP forwarder · {peers.Length} peer(s)",
            _ => peers.Length == 0 ? "0 open WAN ports (idle until a Sovereign Mesh peer is paired)" : $":7443 TLS 1.3 mTLS · {peers.Length} peer(s)",
        };

        var rows = new List<SettingsRowModel>
        {
            new("devices:sovereign-mesh-status", "Tailscale-Free Sovereign Mesh Edge", summary,
                Control: _ => StatusPill(peers.Length > 0 ? StatusKind.Done : StatusKind.Idle, peers.Length > 0 ? $"{peers.Length} paired" : "0 WAN ports")) { Below = _ => new ActionRowNode([
                    Kit.Button("Generate Peer Invite / QR", new SettingsGenerateSovereignMeshInvite(Environment.MachineName), ButtonVariant.Primary, Icons.KeyRound, "settings:mesh:generate-invite", small: true),
                    .. !string.IsNullOrWhiteSpace(state.SovereignPeerInviteUri)
                        ? [Kit.Button("Copy intochat://peer/v1 link", new Intent(IntentKind.Copy, state.SovereignPeerInviteUri!), ButtonVariant.Soft, "copy", "settings:mesh:copy-invite", small: true)]
                        : Array.Empty<Node>(),
                ], MaxVisible: 3, AutomationName: "Sovereign Mesh pairing actions") },
            new("devices:sovereign-mesh-accept", "Pair via intochat://peer/v1 URI",
                "Paste a Sovereign Mesh invite link from your MacBook, Windows PC, or Phone (zero Tailscale / zero coordinator).") { Below = _ => Field("Sovereign Peer URI", FieldKind.Text, "intochat://peer/v1?…", "inline:sovereign-mesh-invite")
                    .InlineSave("idle", "Pair peer")
                    .Sends(new SettingsInlineSave("sovereign-mesh-invite")) with { AutomationName = "Accept Sovereign Mesh invite URI" } },
        };
        if (!string.IsNullOrWhiteSpace(state.SovereignPeerInviteUri))
        {
            rows.Insert(1, new SettingsRowModel("devices:sovereign-mesh-invite-preview", "Active Sovereign Peer Pairing Link", state.SovereignPeerInviteUri));
        }

        return new SettingsGroupModel("sovereign-mesh-edge", "Sovereign Mesh Edge", rows);
    }

    private static string FormatSlotSummary(HostSystemUpdateSnapshot snap)
    {
        var staged = string.IsNullOrWhiteSpace(snap.StagedSlotVersion) ? "none" : $"v{snap.StagedSlotVersion}";
        return $"Slot {snap.ActiveSlot} · v{snap.CurrentVersion} · Staged: {staged} · dm-verity {(snap.DmVerityVerified ? "verified" : "unverified")}";
    }

    private static Node RenderAttestationPills(HostSystemUpdateSnapshot snap) => HStack(
        Space.Sm,
        StatusPill(snap.DmVerityVerified ? StatusKind.Done : StatusKind.NeedsYou, snap.DmVerityVerified ? "dm-verity Verified" : "dm-verity Pending"),
        StatusPill(snap.Phase == HostSystemUpdatePhase.ReadyToReboot ? StatusKind.Working : StatusKind.Idle, snap.Phase.ToString()));
}
