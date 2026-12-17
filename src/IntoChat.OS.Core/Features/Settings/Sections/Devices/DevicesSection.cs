using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.ComputeFabric;
using IntoChat.ComputeFabric.Screens;
using IntoChat.Mesh.Domain;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Screens;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>This PC's cloud link, its enrolled devices, and what it lends the brain.</summary>
internal sealed class DevicesSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["devices"];

    public Node Render(string pageId, SettingsContext context)
    {
        var state = context.App.Devices;
        return SettingsPageRenderer.Render(
            state.IsCloudTopology ? ConnectedDevicesPage(state) : PairingPage(state),
            context);
    }

    private static SettingsPageModel PairingPage(DevicesSettingsState state)
    {
        var linked = state.DeviceLinkState == LinkState.Connected;
        var statusLabel = state.DeviceLinkState switch
        {
            LinkState.Connected => string.IsNullOrWhiteSpace(state.DeviceLinkCircleId)
                ? $"Linked to {state.DeviceLinkServer ?? state.CloudLinkUrl}"
                : $"Linked to {state.DeviceLinkServer ?? state.CloudLinkUrl}  ·  Circle {state.DeviceLinkCircleId}",
            LinkState.Offline => $"Offline  ·  {state.DeviceLinkServer ?? state.CloudLinkUrl}",
            LinkState.Revoked => "Revoked  ·  Link this PC again",
            _ => "Not linked",
        };
        var statusKind = state.DeviceLinkState switch
        {
            LinkState.Connected => StatusKind.Done,
            LinkState.Offline => StatusKind.Working,
            LinkState.Revoked => StatusKind.Error,
            _ => StatusKind.Idle,
        };

        var browserLinkUrl = DeviceEnrollUri.BuildBrowserLinkUrl(
            Uri.TryCreate(state.CloudLinkUrl, UriKind.Absolute, out var parsedCloud) ? parsedCloud : null).AbsoluteUri;
        var capabilityPills = (state.DeviceLinkCapabilities is { Length: > 0 } caps ? caps : ["None advertised"])
            .Select(cap => (Node)new TagPill(FormatCapabilityLabel(cap), "neutral", IconForCapability(cap)))
            .ToArray();

        var pairingRows = new List<SettingsRowModel>
        {
            new("devices:status", "Cloud link status",
                state.DeviceLinkLastContactedAt is { } lastSeen ? $"Last heartbeat  ·  {lastSeen.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC" : null,
                Control: _ => StatusPill(statusKind, statusLabel),
                Below: _ => HStack(Space.Sm, capabilityPills)),
        };

        if (!string.IsNullOrWhiteSpace(state.PendingEnrollmentServerOrigin))
        {
            pairingRows.Add(new SettingsRowModel("devices:pending-enrollment", "Confirm cloud link",
                "A browser handoff requested linking this PC. Verify the server address before confirming.",
                Below: ctx => VStack(Space.Sm)[
                    HStack(Space.Sm)[
                        new TagPill(state.PendingEnrollmentServerOrigin!, "accent", "link"),
                        state.PendingEnrollmentExpiresAt is { } pendingExp
                            ? MutedText($"Expires {pendingExp.UtcDateTime:HH:mm} UTC").Tabular().ToNode()
                            : null
                    ],
                    HStack(Space.Sm)[
                        PrimaryButton("Link this PC", "link")
                            .Key("settings:devices:confirm-pending")
                            .Small()
                            .Sends(new SettingsConfirmPendingEnrollment()),
                        Button("Cancel", "x")
                            .Key("settings:devices:cancel-pending")
                            .Small()
                            .Sends(new SettingsCancelPendingEnrollment())
                    ]
                ]));
        }

        if (!string.IsNullOrWhiteSpace(state.DevicePairingFeedback))
        {
            pairingRows.Add(new SettingsRowModel("devices:feedback", "Device pairing",
                Custom: new SettingsCustomField(ctx => Banner(
                    ctx.App.Devices.DevicePairingFeedbackIsError ? "Pairing notice" : "Device pairing",
                    ctx.App.Devices.DevicePairingFeedback ?? "",
                    tone: ctx.App.Devices.DevicePairingFeedbackIsError ? "error" : "info"))));
        }

        pairingRows.Add(new SettingsRowModel("devices:actions", "Pairing actions",
            Below: _ => OverflowSafeActionRow(
            [
                PrimaryButton("Connect in browser", "external-link")
                    .Key("settings:devices:connect-browser")
                    .Small()
                    .Sends(new SettingsLaunchBrowserPairing(state.CloudLinkUrl))
                    .ToNode(),
                SoftButton("Copy browser link", "copy")
                    .Key("settings:devices:copy-browser-link")
                    .Small()
                    .WithIntent(IntentKind.Copy, browserLinkUrl)
                    .ToNode(),
                SoftButton(state.ShowManualPairingForm ? "Hide pairing code" : "Enter pairing code", Icons.KeyRound)
                    .Key("settings:devices:toggle-manual-code")
                    .Small()
                    .Sends(new SettingsToggleManualPairing())
                    .ToNode(),
                SoftButton("Refresh devices", "refresh-cw")
                    .Key("settings:devices:refresh")
                    .Small()
                    .Sends(new SettingsRefreshDevices())
                    .ToNode(),
                .. linked
                    ?
                    [
                        DangerButton("Disconnect PC", "log-out")
                            .Key("settings:devices:disconnect")
                            .Small()
                            .Sends(new SettingsDisconnectDevice())
                            .ToNode()
                    ]
                    : Array.Empty<Node>(),
            ], maxVisible: 3, automationName: "Pairing actions")));

        if (state.ShowManualPairingForm)
        {
            pairingRows.Add(new SettingsRowModel("devices:manual-form", "Manual pairing code",
                Below: ctx => SettingsControls.PairDeviceForm(ctx.Children, ctx.App.Devices)));
        }

        return new SettingsPageModel(
            "devices",
            "Connect this PC to IntoChat Cloud",
            "Manage Sovereign ComputeFabric GPUs, personal NVIDIA PAIR clusters, Tailscale-free Sovereign Mesh pairing, and IntoChat Cloud VFS.",
            [
                BuildSovereignSystemUpdateGroup(state),
                BuildSovereignMeshAndCloudVfsGroup(state),
                BuildSovereignComputeFabricGroup(state),
                new SettingsGroupModel("cloud-pairing", "IntoChat Cloud Relay (Optional)", pairingRows),
                new SettingsGroupModel("pc-access", "PC resource access",
                [
                    new SettingsRowModel("devices:consent-code", "Run code on this PC",
                        Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowClientCodeSandbox, "Run code on this PC", state.AllowClientCodeSandbox)),
                    new SettingsRowModel("devices:consent-folders", "Shared folders",
                        Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowWindowsFolderGateway, "Shared folders", state.AllowWindowsFolderGateway)),
                    new SettingsRowModel("devices:consent-console", "Interactive shell",
                        Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowConsole, "Interactive shell", state.AllowConsole, tag: "Person only")),
                    new SettingsRowModel("devices:consent-engineering", "Self-improving engineering on this PC",
                        Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowConnectedEngineering, "Self-improving engineering on this PC", state.AllowConnectedEngineering, tag: "Desktop only")),
                    new SettingsRowModel("devices:allow-lan-mobile", "Allow LAN / Mobile access",
                        "Listen on your local network (0.0.0.0) with paired authentication so Flutter mobile clients can connect.",
                        Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowLanMobile, "Allow LAN / Mobile access", state.AllowLanMobile, tag: "Restart required")),
                ]),
            ],
            BackLabel: "Back to General",
            Back: _ => Sends(new SettingsNavigate("general")));
    }

    private static SettingsGroupModel BuildSovereignSystemUpdateGroup(DevicesSettingsState state)
    {
        var snap = state.SystemUpdate;
        var rows = new List<SettingsRowModel>();

        if (snap is not null)
        {
            rows.Add(new SettingsRowModel(
                "devices:system-update-status",
                "Sovereign OS A/B Partition & dm-verity Attestation",
                SystemUpdateSection.FormatSlotSummary(snap),
                Below: _ => SystemUpdateSection.RenderAttestationPills(snap)));
        }

        rows.Add(new SettingsRowModel(
            "devices:system-update-actions",
            "Atomic System Update & Hardware Self-Test",
            state.SiliconSelfTest is { } selfTest
                ? $"Silicon self-test: {selfTest.PanelRefreshRateHz}Hz · D3cold {(selfTest.D3ColdIdleEntryVerified ? "verified" : "off")} · Open WAN TCP ports: {selfTest.OpenWanTcpPortsCount}"
                : "Ed25519 + dm-verity inactive-slot updates and read-only RTX/PipeWire/TPM2 self-test.",
            Below: _ => OverflowSafeActionRow(
            [
                SoftButton("Check for Updates", "refresh-cw")
                    .Key("settings:system-update:check")
                    .Small()
                    .Sends(new SettingsCheckSystemUpdate())
                    .ToNode(),
                .. snap?.AvailableRelease is not null && snap.Phase != SystemUpdatePhase.ReadyToReboot
                    ?
                    [
                        PrimaryButton($"Stage Update v{snap.AvailableRelease.Version}", "download")
                            .Key("settings:system-update:stage")
                            .Small()
                            .Sends(new SettingsStageSystemUpdate())
                            .ToNode()
                    ]
                    : Array.Empty<Node>(),
                .. snap?.Phase == SystemUpdatePhase.ReadyToReboot
                    ?
                    [
                        PrimaryButton("Reboot to Apply Update (3s)", "power")
                            .Key("settings:system-update:reboot")
                            .Small()
                            .Sends(new SettingsRebootIntoUpdate())
                            .ToNode()
                    ]
                    : Array.Empty<Node>(),
                SoftButton("Run Hardware & Security Self-Test", "shield-check")
                    .Key("settings:system-update:selftest")
                    .Small()
                    .Sends(new SettingsRunSiliconSelfTest())
                    .ToNode(),
            ], maxVisible: 3, automationName: "System update actions")));

        return new SettingsGroupModel("sovereign-system-update", "Sovereign OS System Update", rows);
    }

    private static SettingsGroupModel BuildSovereignComputeFabricGroup(DevicesSettingsState state)
    {
        var fabric = state.ComputeFabric;
        var policy = fabric?.SharePolicy ?? new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: false);
        var rows = new List<SettingsRowModel>();

        if (fabric is not null)
        {
            rows.Add(new SettingsRowModel(
                "devices:compute-telemetry",
                "Local GPU & thermal telemetry",
                ComputeFabricScreenSection.FormatVramAndThermalSummary(fabric.Telemetry),
                Below: _ => ComputeFabricScreenSection.RenderTelemetryBadges(fabric)));
        }

        rows.Add(new SettingsRowModel(
            "devices:compute-share-actions",
            "Sovereign GPU cluster & Mesh lending",
            $"Battery floor {policy.MinBatteryPercentOnUnplugged}% · Max temp {policy.MaxGpuTemperatureCelsius}°C · Voice P0 preemption {(policy.PauseDuringOwnerVoiceCall ? "active" : "off")}",
            Below: _ => OverflowSafeActionRow(
            [
                SoftButton(policy.AllowPersonalPairCluster ? "Disable NVIDIA PAIR" : "Enable NVIDIA PAIR", "cpu")
                    .Key("settings:compute:toggle-pair")
                    .Small()
                    .Sends(new SettingsUpdateGpuSharePolicy(!policy.AllowPersonalPairCluster, policy.AllowMeshFriendLending, policy.MinBatteryPercentOnUnplugged, policy.MaxGpuTemperatureCelsius, policy.PauseDuringOwnerVoiceCall))
                    .ToNode(),
                SoftButton(policy.AllowMeshFriendLending ? "Disable Friend GPU lending" : "Allow Friend GPU lending", "share-2")
                    .Key("settings:compute:toggle-mesh-friends")
                    .Small()
                    .Sends(new SettingsUpdateGpuSharePolicy(policy.AllowPersonalPairCluster, !policy.AllowMeshFriendLending, policy.MinBatteryPercentOnUnplugged, policy.MaxGpuTemperatureCelsius, policy.PauseDuringOwnerVoiceCall))
                    .ToNode(),
                PrimaryButton("Pair Personal RTX (6-digit PIN)", Icons.KeyRound)
                    .Key("settings:compute:start-pair-pin")
                    .Small()
                    .Sends(new SettingsStartNvidiaPairPin("Personal RTX Cluster"))
                    .ToNode(),
            ], maxVisible: 3, automationName: "Compute cluster actions")));

        if (state.ActivePairPinTicket is { } pinTicket)
        {
            rows.Add(new SettingsRowModel(
                "devices:compute-active-pin",
                $"NVIDIA PAIR PIN · {pinTicket.SixDigitPin}",
                $"Bound strictly to wg-personal0 (no LAN mDNS) · Expires {pinTicket.ExpiresAtUtc.UtcDateTime:HH:mm:ss} UTC"));
        }

        foreach (var node in fabric?.PairNodes ?? [])
        {
            rows.Add(new SettingsRowModel(
                $"devices:pair-node:{node.NodeId}",
                $"{node.ClusterLabel} ({node.NodeId})",
                node.WireGuardEndpoint,
                Control: _ => DangerButton("Unpair", Icons.Trash2)
                    .Key($"settings:compute:remove-pair:{node.NodeId}")
                    .Small()
                    .Sends(new SettingsRemoveNvidiaPairNode(node.NodeId))));
        }

        foreach (var peer in state.MeshStatus?.Peers ?? [])
        {
            var routeMode = state.MeshTunnelStatus?.Routes.FirstOrDefault(r => string.Equals(r.PeerId, peer.PeerId, StringComparison.Ordinal))?.Mode;
            var transportTag = routeMode switch
            {
                MeshTunnelTransportMode.UserspaceWireGuard => "Userspace WireGuard",
                MeshTunnelTransportMode.DirectTls7443 => ":7443 Direct mTLS",
                MeshTunnelTransportMode.BlindRelayFallback => "BlindMeshRelay",
                _ => !string.IsNullOrWhiteSpace(peer.WireGuardEndpointHint) ? "WireGuard / :7443" : ":7443 Direct mTLS",
            };
            rows.Add(new SettingsRowModel(
                $"devices:mesh-peer:{peer.PeerId}",
                $"Mesh peer · {peer.PeerId}",
                $"{peer.EndpointUri} · {transportTag} · {peer.MaxRequestsPerMinute} req/min",
                Control: _ => DangerButton("Revoke", Icons.Trash2)
                    .Key($"settings:compute:revoke-mesh:{peer.PeerId}")
                    .Small()
                    .Sends(new SettingsRevokeMeshPeer(peer.PeerId))));
        }

        return new SettingsGroupModel("sovereign-compute-fabric", "Sovereign ComputeFabric & NVIDIA PAIR", rows);
    }

    private static SettingsGroupModel BuildSovereignMeshAndCloudVfsGroup(DevicesSettingsState state)
    {
        var tunnel = state.MeshTunnelStatus;
        var peers = state.MeshStatus?.Peers ?? [];
        var cloud = state.IntoChatCloud;
        var activeMode = cloud?.Mode ?? IntoChatCloudMode.PrivateMeshOnly;
        var activePolicy = cloud?.ReplicaPolicy ?? DeviceReplicaPolicy.SmartLruCache;

        var transportSummary = tunnel?.ActiveMode switch
        {
            MeshTunnelTransportMode.UserspaceWireGuard => $"Userspace WireGuard ({tunnel.ActiveSocks5ProxyUri ?? "wg-socks"}) · {peers.Length} peer(s)",
            MeshTunnelTransportMode.DirectTls7443 => $"Direct :7443 TLS 1.3 mTLS · {peers.Length} peer(s)",
            MeshTunnelTransportMode.BlindRelayFallback => $"BlindMeshRelay UDP forwarder · {peers.Length} peer(s)",
            _ => peers.Length == 0 ? "0 open WAN ports (idle until a Sovereign Mesh peer is paired)" : $":7443 TLS 1.3 mTLS · {peers.Length} peer(s)",
        };

        var rows = new List<SettingsRowModel>
        {
            new(
                "devices:sovereign-mesh-status",
                "Tailscale-Free Sovereign Mesh Edge",
                transportSummary,
                Control: _ => StatusPill(
                    peers.Length > 0 ? StatusKind.Done : StatusKind.Idle,
                    peers.Length > 0 ? $"{peers.Length} paired" : "0 WAN ports"),
                Below: _ => OverflowSafeActionRow(
                [
                    PrimaryButton("Generate Peer Invite / QR", Icons.KeyRound)
                        .Key("settings:mesh:generate-invite")
                        .Small()
                        .Sends(new SettingsGenerateSovereignMeshInvite(Environment.MachineName))
                        .ToNode(),
                    .. !string.IsNullOrWhiteSpace(state.SovereignPeerInviteUri)
                        ?
                        [
                            SoftButton("Copy intochat://peer/v1 link", "copy")
                                .Key("settings:mesh:copy-invite")
                                .Small()
                                .WithIntent(IntentKind.Copy, state.SovereignPeerInviteUri!)
                                .ToNode()
                        ]
                        : Array.Empty<Node>(),
                ], maxVisible: 3, automationName: "Sovereign Mesh pairing actions")),
            new(
                "devices:sovereign-mesh-accept",
                "Pair via intochat://peer/v1 URI",
                "Paste a Sovereign Mesh invite link from your MacBook, Windows PC, or Phone (zero Tailscale / zero coordinator).",
                Below: _ => InlineSaveField("Sovereign Peer URI", "intochat://peer/v1?…", state: "idle", saveLabel: "Pair peer")
                    .Key("inline:sovereign-mesh-invite")
                    .NoLabel()
                    .AutomationName("Accept Sovereign Mesh invite URI")
                    .Sends(new SettingsInlineSave("sovereign-mesh-invite"))
                    .ToNode()),
            new(
                "devices:intochat-cloud-mode",
                "IntoChat Cloud VFS Mode",
                $"Mode: {activeMode} · Replica policy: {activePolicy}" + (cloud?.ProjectedLocalFolder is { Length: > 0 } folder ? $" · Folder: {folder}" : string.Empty),
                Below: _ => VStack(Space.Xs)[
                    OverflowSafeActionRow(
                    [
                        (activeMode == IntoChatCloudMode.PrivateMeshOnly
                            ? PrimaryButton("Private Mesh Only", "shield-check")
                            : SoftButton("Private Mesh Only", "shield-check"))
                            .Key("settings:cloud-vfs:mode:private-mesh")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.PrivateMeshOnly, activePolicy))
                            .ToNode(),
                        (activeMode == IntoChatCloudMode.ProvisionedCloud
                            ? PrimaryButton("Provisioned Cloud", "cloud")
                            : SoftButton("Provisioned Cloud", "cloud"))
                            .Key("settings:cloud-vfs:mode:provisioned-cloud")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.ProvisionedCloud, activePolicy))
                            .ToNode(),
                        (activeMode == IntoChatCloudMode.HybridMeshAndCloud
                            ? PrimaryButton("Hybrid Mesh + Cloud", "layers")
                            : SoftButton("Hybrid Mesh + Cloud", "layers"))
                            .Key("settings:cloud-vfs:mode:hybrid")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.HybridMeshAndCloud, activePolicy))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "IntoChat Cloud VFS mode"),
                    OverflowSafeActionRow(
                    [
                        (activePolicy == DeviceReplicaPolicy.FullReplica
                            ? PrimaryButton("Full Replica", "hard-drive")
                            : SoftButton("Full Replica", "hard-drive"))
                            .Key("settings:cloud-vfs:policy:full")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.FullReplica))
                            .ToNode(),
                        (activePolicy == DeviceReplicaPolicy.SmartLruCache
                            ? PrimaryButton("Smart LRU Cache", "zap")
                            : SoftButton("Smart LRU Cache", "zap"))
                            .Key("settings:cloud-vfs:policy:lru")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.SmartLruCache))
                            .ToNode(),
                        (activePolicy == DeviceReplicaPolicy.OnDemandStream
                            ? PrimaryButton("On-Demand Stream", "radio")
                            : SoftButton("On-Demand Stream", "radio"))
                            .Key("settings:cloud-vfs:policy:stream")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.OnDemandStream))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "Device replica policy")
                ]),
        };

        if (!string.IsNullOrWhiteSpace(state.SovereignPeerInviteUri))
        {
            rows.Insert(1, new SettingsRowModel(
                "devices:sovereign-mesh-invite-preview",
                "Active Sovereign Peer Pairing Link",
                state.SovereignPeerInviteUri));
        }

        return new SettingsGroupModel("sovereign-mesh-edge", "Sovereign Mesh & IntoChat Cloud VFS", rows);
    }

    private static SettingsPageModel ConnectedDevicesPage(DevicesSettingsState state)
    {
        var devices = state.EnrolledDevices ?? [];
        var sectionRows = new List<SettingsRowModel>();
        if (!string.IsNullOrWhiteSpace(state.DevicePairingFeedback))
        {
            sectionRows.Add(new SettingsRowModel("devices:feedback", "Connected devices",
                Custom: new SettingsCustomField(ctx => Banner(
                    ctx.App.Devices.DevicePairingFeedbackIsError ? "Enrollment notice" : "Connected devices",
                    ctx.App.Devices.DevicePairingFeedback ?? "",
                    tone: ctx.App.Devices.DevicePairingFeedbackIsError ? "error" : "info"))));
        }

        sectionRows.Add(new SettingsRowModel("devices:cloud-actions", "Enrollment",
            Below: _ => HStack(Space.Sm)[
                PrimaryButton("Link new PC", Icons.Plus)
                    .Key("settings:devices:mint-code")
                    .Small()
                    .Sends(new SettingsMintEnrollmentCode(state.CloudLinkUrl)),
                SoftButton("Refresh devices", "refresh-cw")
                    .Key("settings:devices:refresh")
                    .Small()
                    .Sends(new SettingsRefreshDevices()),
                !string.IsNullOrWhiteSpace(state.MintedEnrollmentCode)
                    ? SoftButton("Copy code", "copy")
                        .Key("settings:devices:copy-code")
                        .Small()
                        .WithIntent(IntentKind.Copy, state.MintedEnrollmentCode!)
                        .ToNode()
                    : null,
                !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri)
                    ? SoftButton("Copy handoff link", "copy")
                        .Key("settings:devices:copy-handoff")
                        .Small()
                        .WithIntent(IntentKind.Copy, state.MintedEnrollmentHandoffUri!)
                        .ToNode()
                    : null
            ]));

        if (!string.IsNullOrWhiteSpace(state.MintedEnrollmentCode))
        {
            sectionRows.Add(new SettingsRowModel("devices:minted-code", "New pairing code",
                state.MintedEnrollmentExpiresAt is { } exp ? $"Expires {exp.UtcDateTime:yyyy-MM-dd HH:mm} UTC" : "Short-lived single-use code",
                Below: _ => VStack(Space.Xs)[
                    Text($"Code  ·  {state.MintedEnrollmentCode}").Tabular(),
                    !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri)
                        ? MutedText($"Handoff link  ·  {state.MintedEnrollmentHandoffUri}").Tabular().ToNode()
                        : null
                ]));
        }

        var deviceRows = new List<SettingsRowModel>();
        foreach (var device in devices)
        {
            var caps = (device.AdvertisedCapabilities ?? [])
                .Select(cap => (Node)new TagPill(FormatCapabilityLabel(cap), "neutral", IconForCapability(cap)))
                .ToArray();
            var lastSeen = device.LastHeartbeatAt is { } hb ? $"Last seen  ·  {hb.UtcDateTime:HH:mm:ss} UTC" : null;
            deviceRows.Add(new SettingsRowModel(
                $"devices:enrolled:{device.MachineId}",
                device.DeviceName,
                lastSeen,
                Control: _ => HStack(Space.Sm)[
                    StatusPill(
                        device.Revoked ? StatusKind.Error : device.Online ? StatusKind.Done : StatusKind.Idle,
                        device.Revoked ? "Revoked" : device.Online ? "Online" : "Offline"),
                    !device.Revoked
                        ? DangerButton("Revoke", Icons.Trash2)
                            .Key($"settings:devices:revoke:{device.MachineId}")
                            .Small()
                            .Sends(new SettingsRevokeEnrolledDevice(device.MachineId))
                            .ToNode()
                        : null
                ],
                Below: caps.Length > 0 ? (SettingsContext _) => HStack(Space.Sm, caps).ToNode() : null));
        }

        if (deviceRows.Count == 0)
        {
            deviceRows.Add(new SettingsRowModel("devices:none", "No connected PCs yet",
                Custom: new SettingsCustomField(_ => Empty("No connected PCs yet", "Link your Windows PC to run code and access shared folders from this cloud brain."))));
        }

        return new SettingsPageModel(
            "devices",
            "Connected devices",
            "Manage paired Windows PCs enrolled in this cloud brain and inspect their live capabilities.",
            [
                new SettingsGroupModel("enrollment", "Link a device", sectionRows),
                new SettingsGroupModel("enrolled", "Enrolled PCs", deviceRows),
            ],
            BackLabel: "Back to General",
            Back: _ => Sends(new SettingsNavigate("general")));
    }

    private static string FormatCapabilityLabel(string capability) => capability switch
    {
        ClientComputeConsentPolicy.CodeSandboxCapability => "Run code on this PC",
        ClientComputeConsentPolicy.WindowsFolderGatewayCapability => "Shared folders",
        ClientComputeConsentPolicy.ConsoleCapability => "Interactive shell",
        ClientComputeConsentPolicy.ConnectedEngineeringCapability => "Connected engineering",
        _ => capability,
    };

    private static string IconForCapability(string capability) => capability switch
    {
        ClientComputeConsentPolicy.CodeSandboxCapability => "cpu",
        ClientComputeConsentPolicy.WindowsFolderGatewayCapability => "folder-check",
        ClientComputeConsentPolicy.ConsoleCapability => "terminal",
        ClientComputeConsentPolicy.ConnectedEngineeringCapability => "git-branch",
        _ => "monitor",
    };
}
