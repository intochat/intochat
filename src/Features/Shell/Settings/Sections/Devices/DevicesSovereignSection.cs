using System.Globalization;
using DigitalBrain.UI;
using IntoChat.ComputeFabric;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

internal static class DevicesSovereignSection
{
    internal static SettingsGroupModel BuildSovereignSystemUpdateGroup(DevicesSettingsState state)
    {
        var snap = state.SystemUpdate;
        var rows = new List<SettingsRowModel>();
        if (snap is not null)
        {
            rows.Add(new SettingsRowModel("devices:system-update-status", "Sovereign OS A/B Partition & dm-verity Attestation",
                FormatSlotSummary(snap), Below: _ => RenderAttestationPills(snap)));
        }

        rows.Add(new SettingsRowModel("devices:system-update-actions", "Atomic System Update & Hardware Self-Test",
            state.SiliconSelfTest is { } st
                ? $"Silicon self-test: {st.PanelRefreshRateHz}Hz · D3cold {(st.D3ColdIdleEntryVerified ? "verified" : "off")} · Open WAN TCP ports: {st.OpenWanTcpPortsCount}"
                : "Ed25519 + dm-verity inactive-slot updates and read-only RTX/PipeWire/TPM2 self-test.",
            Below: _ => OverflowSafeActionRow([
                SoftButton("Check for Updates", "refresh-cw").Key("settings:system-update:check").Small().Sends(new SettingsCheckSystemUpdate()).ToNode(),
                .. snap?.AvailableRelease is not null && snap.Phase != HostSystemUpdatePhase.ReadyToReboot
                    ? [PrimaryButton($"Stage Update v{snap.AvailableRelease.Version}", "download").Key("settings:system-update:stage").Small().Sends(new SettingsStageSystemUpdate()).ToNode()]
                    : Array.Empty<Node>(),
                .. snap?.Phase == HostSystemUpdatePhase.ReadyToReboot
                    ? [PrimaryButton("Reboot to Apply Update (3s)", "power").Key("settings:system-update:reboot").Small().Sends(new SettingsRebootIntoUpdate()).ToNode()]
                    : Array.Empty<Node>(),
                SoftButton("Run Hardware & Security Self-Test", "shield-check").Key("settings:system-update:selftest").Small().Sends(new SettingsRunSiliconSelfTest()).ToNode(),
            ], maxVisible: 3, automationName: "System update actions")));

        return new SettingsGroupModel("sovereign-system-update", "Sovereign OS System Update", rows);
    }

    internal static SettingsGroupModel BuildSovereignComputeFabricGroup(DevicesSettingsState state)
    {
        var fabric = state.ComputeFabric;
        var policy = fabric?.SharePolicy ?? new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: false);
        var rows = new List<SettingsRowModel>();
        if (fabric is not null)
        {
            rows.Add(new SettingsRowModel("devices:compute-telemetry", "Local GPU & thermal telemetry",
                FormatVramAndThermalSummary(fabric.Telemetry), Below: _ => RenderTelemetryBadges(fabric)));
        }

        rows.Add(BuildGpuShareActionsRow(policy));
        if (state.ActivePairPinTicket is { } pin)
        {
            rows.Add(new SettingsRowModel("devices:compute-active-pin", $"NVIDIA PAIR PIN · {pin.SixDigitPin}",
                $"Bound strictly to wg-personal0 (no LAN mDNS) · Expires {pin.ExpiresAtUtc.UtcDateTime:HH:mm:ss} UTC"));
        }

        AppendPairAndMeshRows(rows, fabric, state);
        return new SettingsGroupModel("sovereign-compute-fabric", "Sovereign ComputeFabric & NVIDIA PAIR", rows);
    }

    private static SettingsRowModel BuildGpuShareActionsRow(GpuSharePolicy policy) => new(
        "devices:compute-share-actions", "Sovereign GPU cluster & Mesh lending",
        $"Battery floor {policy.MinBatteryPercentOnUnplugged}% · Max temp {policy.MaxGpuTemperatureCelsius}°C · Voice P0 preemption {(policy.PauseDuringOwnerVoiceCall ? "active" : "off")}",
        Below: _ => OverflowSafeActionRow([
            SoftButton(policy.AllowPersonalPairCluster ? "Disable NVIDIA PAIR" : "Enable NVIDIA PAIR", "cpu").Key("settings:compute:toggle-pair").Small()
                .Sends(new SettingsUpdateGpuSharePolicy(!policy.AllowPersonalPairCluster, policy.AllowMeshFriendLending, policy.MinBatteryPercentOnUnplugged, policy.MaxGpuTemperatureCelsius, policy.PauseDuringOwnerVoiceCall)).ToNode(),
            SoftButton(policy.AllowMeshFriendLending ? "Disable Friend GPU lending" : "Allow Friend GPU lending", "share-2").Key("settings:compute:toggle-mesh-friends").Small()
                .Sends(new SettingsUpdateGpuSharePolicy(policy.AllowPersonalPairCluster, !policy.AllowMeshFriendLending, policy.MinBatteryPercentOnUnplugged, policy.MaxGpuTemperatureCelsius, policy.PauseDuringOwnerVoiceCall)).ToNode(),
            PrimaryButton("Pair Personal RTX (6-digit PIN)", Icons.KeyRound).Key("settings:compute:start-pair-pin").Small().Sends(new SettingsStartNvidiaPairPin("Personal RTX Cluster")).ToNode(),
        ], maxVisible: 3, automationName: "Compute cluster actions"));

    private static void AppendPairAndMeshRows(List<SettingsRowModel> rows, ComputeFabricSnapshot? fabric, DevicesSettingsState state)
    {
        foreach (var node in fabric?.PairNodes ?? [])
        {
            rows.Add(new SettingsRowModel($"devices:pair-node:{node.NodeId}", $"{node.ClusterLabel} ({node.NodeId})", node.WireGuardEndpoint,
                Control: _ => DangerButton("Unpair", Icons.Trash2).Key($"settings:compute:remove-pair:{node.NodeId}").Small().Sends(new SettingsRemoveNvidiaPairNode(node.NodeId))));
        }

        foreach (var peer in state.MeshStatus?.Peers ?? [])
        {
            var routeMode = state.MeshTunnelStatus?.Routes.FirstOrDefault(r => string.Equals(r.PeerId, peer.PeerId, StringComparison.Ordinal))?.Mode;
            var transportTag = routeMode switch
            {
                HostMeshTunnelMode.UserspaceWireGuard => "Userspace WireGuard",
                HostMeshTunnelMode.DirectTls7443 => ":7443 Direct mTLS",
                HostMeshTunnelMode.BlindRelayFallback => "BlindMeshRelay",
                _ => !string.IsNullOrWhiteSpace(peer.WireGuardEndpointHint) ? "WireGuard / :7443" : ":7443 Direct mTLS",
            };
            rows.Add(new SettingsRowModel($"devices:mesh-peer:{peer.PeerId}", $"Mesh peer · {peer.PeerId}", $"{peer.EndpointUri} · {transportTag} · {peer.MaxRequestsPerMinute} req/min",
                Control: _ => DangerButton("Revoke", Icons.Trash2).Key($"settings:compute:revoke-mesh:{peer.PeerId}").Small().Sends(new SettingsRevokeMeshPeer(peer.PeerId))));
        }
    }

    internal static SettingsGroupModel BuildSovereignMeshAndCloudVfsGroup(DevicesSettingsState state)
    {
        var tunnel = state.MeshTunnelStatus;
        var peers = state.MeshStatus?.Peers ?? [];
        var cloud = state.IntoChatCloud;
        var activeMode = cloud?.Mode ?? IntoChatCloudMode.PrivateMeshOnly;
        var activePolicy = cloud?.ReplicaPolicy ?? DeviceReplicaPolicy.SmartLruCache;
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
                Control: _ => StatusPill(peers.Length > 0 ? StatusKind.Done : StatusKind.Idle, peers.Length > 0 ? $"{peers.Length} paired" : "0 WAN ports"),
                Below: _ => OverflowSafeActionRow([
                    PrimaryButton("Generate Peer Invite / QR", Icons.KeyRound).Key("settings:mesh:generate-invite").Small().Sends(new SettingsGenerateSovereignMeshInvite(Environment.MachineName)).ToNode(),
                    .. !string.IsNullOrWhiteSpace(state.SovereignPeerInviteUri)
                        ? [SoftButton("Copy intochat://peer/v1 link", "copy").Key("settings:mesh:copy-invite").Small().WithIntent(IntentKind.Copy, state.SovereignPeerInviteUri!).ToNode()]
                        : Array.Empty<Node>(),
                ], maxVisible: 3, automationName: "Sovereign Mesh pairing actions")),
            new("devices:sovereign-mesh-accept", "Pair via intochat://peer/v1 URI",
                "Paste a Sovereign Mesh invite link from your MacBook, Windows PC, or Phone (zero Tailscale / zero coordinator).",
                Below: _ => InlineSaveField("Sovereign Peer URI", "intochat://peer/v1?…", state: "idle", saveLabel: "Pair peer")
                    .Key("inline:sovereign-mesh-invite").NoLabel().AutomationName("Accept Sovereign Mesh invite URI").Sends(new SettingsInlineSave("sovereign-mesh-invite")).ToNode()),
            BuildCloudVfsModeRow(cloud, activeMode, activePolicy),
        };
        if (!string.IsNullOrWhiteSpace(state.SovereignPeerInviteUri))
        {
            rows.Insert(1, new SettingsRowModel("devices:sovereign-mesh-invite-preview", "Active Sovereign Peer Pairing Link", state.SovereignPeerInviteUri));
        }

        return new SettingsGroupModel("sovereign-mesh-edge", "Sovereign Mesh & IntoChat Cloud VFS", rows);
    }

    private static SettingsRowModel BuildCloudVfsModeRow(IntoChatCloudSnapshot? cloud, IntoChatCloudMode activeMode, DeviceReplicaPolicy activePolicy) => new(
        "devices:intochat-cloud-mode", "IntoChat Cloud VFS Mode",
        $"Mode: {activeMode} · Replica policy: {activePolicy}" + (cloud?.ProjectedLocalFolder is { Length: > 0 } folder ? $" · Folder: {folder}" : string.Empty),
        Below: _ => VStack(Space.Xs)[
            OverflowSafeActionRow([
                (activeMode == IntoChatCloudMode.PrivateMeshOnly ? PrimaryButton("Private Mesh Only", "shield-check") : SoftButton("Private Mesh Only", "shield-check")).Key("settings:cloud-vfs:mode:private-mesh").Small().Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.PrivateMeshOnly, activePolicy)).ToNode(),
                (activeMode == IntoChatCloudMode.ProvisionedCloud ? PrimaryButton("Provisioned Cloud", "cloud") : SoftButton("Provisioned Cloud", "cloud")).Key("settings:cloud-vfs:mode:provisioned-cloud").Small().Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.ProvisionedCloud, activePolicy)).ToNode(),
                (activeMode == IntoChatCloudMode.HybridMeshAndCloud ? PrimaryButton("Hybrid Mesh + Cloud", "layers") : SoftButton("Hybrid Mesh + Cloud", "layers")).Key("settings:cloud-vfs:mode:hybrid").Small().Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.HybridMeshAndCloud, activePolicy)).ToNode(),
            ], maxVisible: 3, automationName: "IntoChat Cloud VFS mode"),
            OverflowSafeActionRow([
                (activePolicy == DeviceReplicaPolicy.FullReplica ? PrimaryButton("Full Replica", "hard-drive") : SoftButton("Full Replica", "hard-drive")).Key("settings:cloud-vfs:policy:full").Small().Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.FullReplica)).ToNode(),
                (activePolicy == DeviceReplicaPolicy.SmartLruCache ? PrimaryButton("Smart LRU Cache", "zap") : SoftButton("Smart LRU Cache", "zap")).Key("settings:cloud-vfs:policy:lru").Small().Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.SmartLruCache)).ToNode(),
                (activePolicy == DeviceReplicaPolicy.OnDemandStream ? PrimaryButton("On-Demand Stream", "radio") : SoftButton("On-Demand Stream", "radio")).Key("settings:cloud-vfs:policy:stream").Small().Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.OnDemandStream)).ToNode(),
            ], maxVisible: 3, automationName: "Device replica policy")
        ]);

    private static string FormatSlotSummary(HostSystemUpdateSnapshot snap)
    {
        var staged = string.IsNullOrWhiteSpace(snap.StagedSlotVersion) ? "none" : $"v{snap.StagedSlotVersion}";
        return $"Slot {snap.ActiveSlot} · v{snap.CurrentVersion} · Staged: {staged} · dm-verity {(snap.DmVerityVerified ? "verified" : "unverified")}";
    }

    private static Node RenderAttestationPills(HostSystemUpdateSnapshot snap) => HStack(Space.Sm)[
        StatusPill(snap.DmVerityVerified ? StatusKind.Done : StatusKind.NeedsYou, snap.DmVerityVerified ? "dm-verity Verified" : "dm-verity Pending"),
        StatusPill(snap.Phase == HostSystemUpdatePhase.ReadyToReboot ? StatusKind.Working : StatusKind.Idle, snap.Phase.ToString())
    ];

    private static string FormatVramAndThermalSummary(ThermalBatterySnapshot telemetry)
    {
        var freeGiB = Math.Max(0, telemetry.TotalVramBytes - telemetry.UsedVramBytes) / (1024d * 1024d * 1024d);
        var totalGiB = telemetry.TotalVramBytes / (1024d * 1024d * 1024d);
        var power = telemetry.OnAcPower ? "AC" : $"Battery {telemetry.BatteryPercent}%";
        return string.Create(CultureInfo.InvariantCulture, $"{telemetry.GpuName} · {freeGiB:0.##}/{totalGiB:0.##} GiB VRAM free · {telemetry.TemperatureCelsius}°C · {power}");
    }

    private static Node RenderTelemetryBadges(ComputeFabricSnapshot fabric)
    {
        var thermalThrottled = fabric.Telemetry.TemperatureCelsius >= fabric.SharePolicy.MaxGpuTemperatureCelsius;
        return HStack(Space.Sm)[
            StatusPill(thermalThrottled ? StatusKind.Error : StatusKind.Done, thermalThrottled ? "Thermal throttled" : "Thermal nominal"),
            StatusPill(fabric.SharePolicy.AllowPersonalPairCluster ? StatusKind.Done : StatusKind.Idle, fabric.SharePolicy.AllowPersonalPairCluster ? "NVIDIA PAIR ready" : "PAIR paused")
        ];
    }
}
