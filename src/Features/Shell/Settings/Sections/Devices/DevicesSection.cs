using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

internal sealed class DevicesSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["devices"];

    public Node Render(string pageId, SettingsContext context)
        => SettingsPageRenderer.Render(context.App.Devices.IsCloudTopology ? ConnectedDevicesPage(context.App.Devices) : PairingPage(context.App.Devices), context);

    private static SettingsPageModel PairingPage(DevicesSettingsState state)
    {
        var pairingRows = BuildPairingRows(state);
        return new SettingsPageModel(
            "devices",
            "Connect this PC to IntoChat Cloud",
            "Manage Sovereign ComputeFabric GPUs, personal NVIDIA PAIR clusters, Tailscale-free Sovereign Mesh pairing, and IntoChat Cloud VFS.",
            [
                DevicesSovereignSection.BuildSovereignSystemUpdateGroup(state),
                DevicesSovereignSection.BuildSovereignMeshAndCloudVfsGroup(state),
                DevicesSovereignSection.BuildSovereignComputeFabricGroup(state),
                new SettingsGroupModel("cloud-pairing", "IntoChat Cloud Relay (Optional)", pairingRows),
                BuildPcAccessGroup(state),
            ],
            BackLabel: "Back to General",
            Back: _ => Sends(new SettingsNavigate("general")));
    }

    private static List<SettingsRowModel> BuildPairingRows(DevicesSettingsState state)
    {
        var linked = state.DeviceLinkState == LinkState.Connected;
        var (statusKind, statusLabel) = FormatLinkStatus(state);
        var browserLinkUrl = DeviceEnrollUri.BuildBrowserLinkUrl(Uri.TryCreate(state.CloudLinkUrl, UriKind.Absolute, out var parsed) ? parsed : null).AbsoluteUri;
        var caps = (state.DeviceLinkCapabilities is { Length: > 0 } c ? c : ["None advertised"])
            .Select(cap => (Node)new TagPill(FormatCapabilityLabel(cap), "neutral", IconForCapability(cap))).ToArray();

        var rows = new List<SettingsRowModel>
        {
            new("devices:status", "Cloud link status",
                state.DeviceLinkLastContactedAt is { } lastSeen ? $"Last heartbeat  ·  {lastSeen.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC" : null,
                Control: _ => StatusPill(statusKind, statusLabel), Below: _ => HStack(Space.Sm, caps)),
        };

        AppendPendingAndFeedbackRows(rows, state);
        rows.Add(BuildPairingActionsRow(state, browserLinkUrl, linked));
        if (state.ShowManualPairingForm)
        {
            rows.Add(new SettingsRowModel("devices:manual-form", "Manual pairing code", Below: ctx => SettingsControls.PairDeviceForm(ctx.Children, ctx.App.Devices)));
        }

        return rows;
    }

    private static (StatusKind Kind, string Label) FormatLinkStatus(DevicesSettingsState state) => state.DeviceLinkState switch
    {
        LinkState.Connected => (StatusKind.Done, string.IsNullOrWhiteSpace(state.DeviceLinkCircleId)
            ? $"Linked to {state.DeviceLinkServer ?? state.CloudLinkUrl}"
            : $"Linked to {state.DeviceLinkServer ?? state.CloudLinkUrl}  ·  Circle {state.DeviceLinkCircleId}"),
        LinkState.Offline => (StatusKind.Working, $"Offline  ·  {state.DeviceLinkServer ?? state.CloudLinkUrl}"),
        LinkState.Revoked => (StatusKind.Error, "Revoked  ·  Link this PC again"),
        _ => (StatusKind.Idle, "Not linked"),
    };

    private static void AppendPendingAndFeedbackRows(List<SettingsRowModel> rows, DevicesSettingsState state)
    {
        if (!string.IsNullOrWhiteSpace(state.PendingEnrollmentServerOrigin))
        {
            rows.Add(new SettingsRowModel("devices:pending-enrollment", "Confirm cloud link",
                "A browser handoff requested linking this PC. Verify the server address before confirming.",
                Below: _ => VStack(Space.Sm)[
                    HStack(Space.Sm)[
                        new TagPill(state.PendingEnrollmentServerOrigin!, "accent", "link"),
                        state.PendingEnrollmentExpiresAt is { } exp ? MutedText($"Expires {exp.UtcDateTime:HH:mm} UTC").Tabular().ToNode() : null,
                    ],
                    HStack(Space.Sm)[
                        PrimaryButton("Link this PC", "link").Key("settings:devices:confirm-pending").Small().Sends(new SettingsConfirmPendingEnrollment()),
                        Button("Cancel", "x").Key("settings:devices:cancel-pending").Small().Sends(new SettingsCancelPendingEnrollment()),
                    ]
                ]));
        }

        if (!string.IsNullOrWhiteSpace(state.DevicePairingFeedback))
        {
            rows.Add(new SettingsRowModel("devices:feedback", "Device pairing",
                Custom: new SettingsCustomField(ctx => Banner(
                    ctx.App.Devices.DevicePairingFeedbackIsError ? "Pairing notice" : "Device pairing",
                    ctx.App.Devices.DevicePairingFeedback ?? "", tone: ctx.App.Devices.DevicePairingFeedbackIsError ? "error" : "info"))));
        }
    }

    private static SettingsRowModel BuildPairingActionsRow(DevicesSettingsState state, string browserLinkUrl, bool linked) => new(
        "devices:actions", "Pairing actions",
        Below: _ => OverflowSafeActionRow([
            PrimaryButton("Connect in browser", "external-link").Key("settings:devices:connect-browser").Small().Sends(new SettingsLaunchBrowserPairing(state.CloudLinkUrl)).ToNode(),
            SoftButton("Copy browser link", "copy").Key("settings:devices:copy-browser-link").Small().WithIntent(IntentKind.Copy, browserLinkUrl).ToNode(),
            SoftButton(state.ShowManualPairingForm ? "Hide pairing code" : "Enter pairing code", Icons.KeyRound).Key("settings:devices:toggle-manual-code").Small().Sends(new SettingsToggleManualPairing()).ToNode(),
            SoftButton("Refresh devices", "refresh-cw").Key("settings:devices:refresh").Small().Sends(new SettingsRefreshDevices()).ToNode(),
            .. linked ? [DangerButton("Disconnect PC", "log-out").Key("settings:devices:disconnect").Small().Sends(new SettingsDisconnectDevice()).ToNode()] : Array.Empty<Node>(),
        ], maxVisible: 3, automationName: "Pairing actions"));

    private static SettingsGroupModel BuildPcAccessGroup(DevicesSettingsState state) => new("pc-access", "PC resource access",
    [
        new SettingsRowModel("devices:consent-code", "Run code on this PC", Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowClientCodeSandbox, "Run code on this PC", state.AllowClientCodeSandbox)),
        new SettingsRowModel("devices:consent-folders", "Shared folders", Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowWindowsFolderGateway, "Shared folders", state.AllowWindowsFolderGateway)),
        new SettingsRowModel("devices:consent-console", "Interactive shell", Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowConsole, "Interactive shell", state.AllowConsole, tag: "Person only")),
        new SettingsRowModel("devices:consent-engineering", "Self-improving engineering on this PC", Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowConnectedEngineering, "Self-improving engineering on this PC", state.AllowConnectedEngineering, tag: "Desktop only")),
        new SettingsRowModel("devices:allow-lan-mobile", "Allow LAN / Mobile access",
            "Listen on your local network (0.0.0.0) with paired authentication so Flutter mobile clients can connect.",
            Below: ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowLanMobile, "Allow LAN / Mobile access", state.AllowLanMobile, tag: "Restart required")),
    ]);

    private static SettingsPageModel ConnectedDevicesPage(DevicesSettingsState state)
    {
        var sectionRows = BuildConnectedDeviceEnrollmentRows(state);
        var deviceRows = BuildEnrolledDeviceRows(state.EnrolledDevices ?? []);
        return new SettingsPageModel("devices", "Connected devices", "Manage paired Windows PCs enrolled in this cloud brain and inspect their live capabilities.",
            [new SettingsGroupModel("enrollment", "Link a device", sectionRows), new SettingsGroupModel("enrolled", "Enrolled PCs", deviceRows)],
            BackLabel: "Back to General", Back: _ => Sends(new SettingsNavigate("general")));
    }

    private static List<SettingsRowModel> BuildConnectedDeviceEnrollmentRows(DevicesSettingsState state)
    {
        var rows = new List<SettingsRowModel>();
        if (!string.IsNullOrWhiteSpace(state.DevicePairingFeedback))
        {
            rows.Add(new SettingsRowModel("devices:feedback", "Connected devices",
                Custom: new SettingsCustomField(ctx => Banner(ctx.App.Devices.DevicePairingFeedbackIsError ? "Enrollment notice" : "Connected devices",
                    ctx.App.Devices.DevicePairingFeedback ?? "", tone: ctx.App.Devices.DevicePairingFeedbackIsError ? "error" : "info"))));
        }

        rows.Add(new SettingsRowModel("devices:cloud-actions", "Enrollment", Below: _ => HStack(Space.Sm)[
            PrimaryButton("Link new PC", Icons.Plus).Key("settings:devices:mint-code").Small().Sends(new SettingsMintEnrollmentCode(state.CloudLinkUrl)),
            SoftButton("Refresh devices", "refresh-cw").Key("settings:devices:refresh").Small().Sends(new SettingsRefreshDevices()),
            !string.IsNullOrWhiteSpace(state.MintedEnrollmentCode) ? SoftButton("Copy code", "copy").Key("settings:devices:copy-code").Small().WithIntent(IntentKind.Copy, state.MintedEnrollmentCode!).ToNode() : null,
            !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri) ? SoftButton("Copy handoff link", "copy").Key("settings:devices:copy-handoff").Small().WithIntent(IntentKind.Copy, state.MintedEnrollmentHandoffUri!).ToNode() : null,
        ]));
        if (!string.IsNullOrWhiteSpace(state.MintedEnrollmentCode))
        {
            rows.Add(new SettingsRowModel("devices:minted-code", "New pairing code",
                state.MintedEnrollmentExpiresAt is { } exp ? $"Expires {exp.UtcDateTime:yyyy-MM-dd HH:mm} UTC" : "Short-lived single-use code",
                Below: _ => VStack(Space.Xs)[
                    Text($"Code  ·  {state.MintedEnrollmentCode}").Tabular(),
                    !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri) ? MutedText($"Handoff link  ·  {state.MintedEnrollmentHandoffUri}").Tabular().ToNode() : null,
                ]));
        }

        return rows;
    }

    private static List<SettingsRowModel> BuildEnrolledDeviceRows(SettingsEnrolledDeviceRow[] devices)
    {
        if (devices.Length == 0)
        {
            return [new SettingsRowModel("devices:none", "No connected PCs yet", Custom: new SettingsCustomField(_ => Empty("No connected PCs yet", "Link your Windows PC to run code and access shared folders from this cloud brain.")))];
        }

        return
        [
            .. devices.Select(device =>
            {
                var caps = (device.AdvertisedCapabilities ?? []).Select(cap => (Node)new TagPill(FormatCapabilityLabel(cap), "neutral", IconForCapability(cap))).ToArray();
                var lastSeen = device.LastHeartbeatAt is { } hb ? $"Last seen  ·  {hb.UtcDateTime:HH:mm:ss} UTC" : null;
                return new SettingsRowModel($"devices:enrolled:{device.MachineId}", device.DeviceName, lastSeen,
                    Control: _ => HStack(Space.Sm)[
                        StatusPill(device.Revoked ? StatusKind.Error : device.Online ? StatusKind.Done : StatusKind.Idle, device.Revoked ? "Revoked" : device.Online ? "Online" : "Offline"),
                        !device.Revoked ? DangerButton("Revoke", Icons.Trash2).Key($"settings:devices:revoke:{device.MachineId}").Small().Sends(new SettingsRevokeEnrolledDevice(device.MachineId)).ToNode() : null,
                    ],
                    Below: caps.Length > 0 ? (SettingsContext _) => HStack(Space.Sm, caps).ToNode() : null);
            }),
        ];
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
