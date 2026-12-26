using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Sdk.Cloud.Link;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Devices;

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
            "Manage Tailscale-free Sovereign Mesh pairing and IntoChat Cloud VFS.",
            [
                DevicesSovereignSection.BuildSovereignSystemUpdateGroup(state),
                DevicesSovereignSection.BuildSovereignMeshAndCloudVfsGroup(state),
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
                Control: _ => StatusPill(statusKind, statusLabel)) { Below = _ => HStack(Space.Sm, caps) },
        };

        AppendPendingAndFeedbackRows(rows, state);
        rows.Add(BuildPairingActionsRow(state, browserLinkUrl, linked));
        if (state.ShowManualPairingForm)
        {
            rows.Add(new SettingsRowModel("devices:manual-form", "Manual pairing code") { Below = ctx => SettingsControls.PairDeviceForm(ctx.Children, ctx.App.Devices) });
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
                "A browser handoff requested linking this PC. Verify the server address before confirming.") { Below = _ => VStack(
                    Space.Sm,
                    HStack(
                        Space.Sm,
                        new TagPill(state.PendingEnrollmentServerOrigin!, "accent", "link"),
                        state.PendingEnrollmentExpiresAt is { } exp ? new Text($"Expires {exp.UtcDateTime:HH:mm} UTC") { Tone = "muted", Tabular = true } : null),
                    HStack(
                        Space.Sm,
                        Kit.Button("Link this PC", new SettingsConfirmPendingEnrollment(), ButtonVariant.Primary, "link", "settings:devices:confirm-pending", small: true),
                        Kit.Button("Cancel", new SettingsCancelPendingEnrollment(), icon: "x", key: "settings:devices:cancel-pending", small: true))) });
        }

        if (!string.IsNullOrWhiteSpace(state.DevicePairingFeedback))
        {
            rows.Add(new SettingsRowModel("devices:feedback", "Device pairing",
                Custom: new SettingsCustomField(ctx => new InfoBar(
                    ctx.App.Devices.DevicePairingFeedbackIsError ? "Pairing notice" : "Device pairing",
                    ctx.App.Devices.DevicePairingFeedback ?? "", ctx.App.Devices.DevicePairingFeedbackIsError ? "error" : "info"))));
        }
    }

    private static SettingsRowModel BuildPairingActionsRow(DevicesSettingsState state, string browserLinkUrl, bool linked) => new(
        "devices:actions", "Pairing actions") { Below = _ => new ActionRowNode([
            Kit.Button("Connect in browser", new SettingsLaunchBrowserPairing(state.CloudLinkUrl), ButtonVariant.Primary, "external-link", "settings:devices:connect-browser", small: true),
            Kit.Button("Copy browser link", new Intent(IntentKind.Copy, browserLinkUrl), ButtonVariant.Soft, "copy", "settings:devices:copy-browser-link", small: true),
            Kit.Button(state.ShowManualPairingForm ? "Hide pairing code" : "Enter pairing code", new SettingsToggleManualPairing(), ButtonVariant.Soft, Icons.KeyRound, "settings:devices:toggle-manual-code", small: true),
            Kit.Button("Refresh devices", new SettingsRefreshDevices(), ButtonVariant.Soft, "refresh-cw", "settings:devices:refresh", small: true),
            .. linked ? [Kit.Button("Disconnect PC", new SettingsDisconnectDevice(), ButtonVariant.DangerSecondary, "log-out", "settings:devices:disconnect", small: true)] : Array.Empty<Node>(),
        ], MaxVisible: 3, AutomationName: "Pairing actions") };

    private static SettingsGroupModel BuildPcAccessGroup(DevicesSettingsState state) => new("pc-access", "PC resource access",
    [
        new SettingsRowModel("devices:consent-code", "Run code on this PC") { Below = ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowClientCodeSandbox, "Run code on this PC", state.AllowClientCodeSandbox) },
        new SettingsRowModel("devices:consent-folders", "Shared folders") { Below = ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowWindowsFolderGateway, "Shared folders", state.AllowWindowsFolderGateway) },
        new SettingsRowModel("devices:consent-console", "Interactive shell") { Below = ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowConsole, "Interactive shell", state.AllowConsole, tag: "Person only") },
        new SettingsRowModel("devices:consent-engineering", "Self-improving engineering on this PC") { Below = ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowConnectedEngineering, "Self-improving engineering on this PC", state.AllowConnectedEngineering, tag: "Desktop only") },
        new SettingsRowModel("devices:allow-lan-mobile", "Allow LAN / Mobile access",
            "Listen on your local network (0.0.0.0) with paired authentication so Flutter mobile clients can connect.") { Below = ctx => SettingsControls.ConsentRow(ctx.Children, state.Variables, SettingsControls.AllowLanMobile, "Allow LAN / Mobile access", state.AllowLanMobile, tag: "Restart required") },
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
                Custom: new SettingsCustomField(ctx => new InfoBar(ctx.App.Devices.DevicePairingFeedbackIsError ? "Enrollment notice" : "Connected devices",
                    ctx.App.Devices.DevicePairingFeedback ?? "", ctx.App.Devices.DevicePairingFeedbackIsError ? "error" : "info"))));
        }

        rows.Add(new SettingsRowModel("devices:cloud-actions", "Enrollment") { Below = _ => HStack(
            Space.Sm,
            Kit.Button("Link new PC", new SettingsMintEnrollmentCode(state.CloudLinkUrl), ButtonVariant.Primary, Icons.Plus, "settings:devices:mint-code", small: true),
            Kit.Button("Refresh devices", new SettingsRefreshDevices(), ButtonVariant.Soft, "refresh-cw", "settings:devices:refresh", small: true),
            !string.IsNullOrWhiteSpace(state.MintedEnrollmentCode) ? Kit.Button("Copy code", new Intent(IntentKind.Copy, state.MintedEnrollmentCode!), ButtonVariant.Soft, "copy", "settings:devices:copy-code", small: true) : null,
            !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri) ? Kit.Button("Copy handoff link", new Intent(IntentKind.Copy, state.MintedEnrollmentHandoffUri!), ButtonVariant.Soft, "copy", "settings:devices:copy-handoff", small: true) : null) });
        if (!string.IsNullOrWhiteSpace(state.MintedEnrollmentCode))
        {
            rows.Add(new SettingsRowModel("devices:minted-code", "New pairing code",
                state.MintedEnrollmentExpiresAt is { } exp ? $"Expires {exp.UtcDateTime:yyyy-MM-dd HH:mm} UTC" : "Short-lived single-use code") { Below = _ => VStack(
                    Space.Xs,
                    new Text($"Code  ·  {state.MintedEnrollmentCode}") { Tabular = true },
                    !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri) ? new Text($"Handoff link  ·  {state.MintedEnrollmentHandoffUri}") { Tone = "muted", Tabular = true } : null) });
        }

        return rows;
    }

    private static List<SettingsRowModel> BuildEnrolledDeviceRows(SettingsEnrolledDeviceRow[] devices)
    {
        if (devices.Length == 0)
        {
            return [new SettingsRowModel("devices:none", "No connected PCs yet", Custom: new SettingsCustomField(_ => new EmptyStateNode("No connected PCs yet", "Link your Windows PC to run code and access shared folders from this cloud brain.")))];
        }

        return
        [
            .. devices.Select(device =>
            {
                var caps = (device.AdvertisedCapabilities ?? []).Select(cap => (Node)new TagPill(FormatCapabilityLabel(cap), "neutral", IconForCapability(cap))).ToArray();
                var lastSeen = device.LastHeartbeatAt is { } hb ? $"Last seen  ·  {hb.UtcDateTime:HH:mm:ss} UTC" : null;
                return new SettingsRowModel($"devices:enrolled:{device.MachineId}", device.DeviceName, lastSeen,
                    Control: _ => HStack(
                        Space.Sm,
                        StatusPill(device.Revoked ? StatusKind.Error : device.Online ? StatusKind.Done : StatusKind.Idle, device.Revoked ? "Revoked" : device.Online ? "Online" : "Offline"),
                        !device.Revoked ? Kit.Button("Revoke", new SettingsRevokeEnrolledDevice(device.MachineId), ButtonVariant.DangerSecondary, Icons.Trash2, $"settings:devices:revoke:{device.MachineId}", small: true) : null)) { Below = caps.Length > 0 ? (SettingsContext _) => HStack(Space.Sm, caps) : null };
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
