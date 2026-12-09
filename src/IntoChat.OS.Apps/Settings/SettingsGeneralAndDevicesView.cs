using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Bounded section renderer for Preferences (General, Desktop &amp; Dock) and
/// Devices / Cloud Pairing subpages.
/// </summary>
internal static class SettingsGeneralAndDevicesView
{
    public static Node RenderGeneralSection(GeneralAppearanceState state, SettingsChildren children) =>
        SettingsPage(
            "general",
            "General",
            [
                // A single panel, like the platform's own settings: one row per choice, no group label,
                // no page-level Save. Every change is written and confirmed in place.
                SettingsSection("preferences", string.Empty,
                [
                    SettingRow("general:theme-mode", "Appearance", "Light, dark, or follow your computer.",
                        control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.ThemeMode, "Appearance mode", state.ThemeMode,
                            [.. SettingChoices.ThemeModes.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                    SettingRow("general:language", "Language", "For menus, buttons and Ino's replies.",
                        control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.Language, "Language", state.Language,
                            ComboOptions(SettingChoices.Languages, state.Language))),
                    SettingRow("general:time-zone", "Time zone", "Used for dates, schedules and usage reports.",
                        control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.TimeZoneChoice, "Time zone", state.TimeZone,
                            ComboOptions(SettingChoices.TimeZones, state.TimeZone))),
                    SettingRow("general:date-format", "Date format", "How dates appear in sessions, tables and exports.",
                        control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.DateFormatChoice, "Date format", state.DateFormat,
                            ComboOptions(SettingChoices.DateFormats, state.DateFormat))),
                ]),
            ],
            line: "How IntoChat looks, reads and writes dates.");

    private static IReadOnlyList<ComboBoxOption> ComboOptions(IReadOnlyList<SettingChoice> choices, string? current)
    {
        var options = choices.Select(static c => new ComboBoxOption(c.Id, c.Label)).ToList();
        if (!string.IsNullOrWhiteSpace(current) && !options.Any(option => string.Equals(option.Id, current, StringComparison.Ordinal)))
        {
            options.Insert(0, new ComboBoxOption(current, current));
        }
        return options;
    }

    public static Node RenderDesktopSection(GeneralAppearanceState state, SettingsChildren children) =>
        SettingsPage(
            "desktop",
            "Desktop & Dock",
            [
                SettingsSection("desktop", "Desktop",
                [
                    SettingRow("desktop:tone", "Desktop colour", "The plain colour behind your windows.",
                        below: HStack(Space.Sm)[
                            SettingsViewRenderer.PrefButton(state, "tone-cream", "Cream", state.DesktopTone == "cream", themeMode: state.ThemeMode, desktopTone: "cream"),
                            SettingsViewRenderer.PrefButton(state, "tone-sand", "Sand", state.DesktopTone == "sand", themeMode: state.ThemeMode, desktopTone: "sand"),
                            SettingsViewRenderer.PrefButton(state, "tone-peat", "Peat", state.DesktopTone == "peat", themeMode: state.ThemeMode, desktopTone: "peat"),
                            SettingsViewRenderer.PrefButton(state, "tone-ink", "Ink", state.DesktopTone == "ink", themeMode: state.ThemeMode, desktopTone: "ink")
                        ]),
                    SettingRow("desktop:style-preset", "Style", "Choose how IntoChat looks.",
                        control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.StylePreset, "Style preset", state.StylePreset,
                            [.. SettingChoices.StylePresets.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                    SettingRow("desktop:bar-layout", "Bar layout", "Where the system bar and Dock sit.",
                        control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.BarLayout, "Bar layout", state.BarLayout,
                            [.. SettingChoices.BarLayouts.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                ]),
                SettingsSection("bar", "Bar",
                [
                    SettingRow("desktop:bar-notifications", "Notifications",
                        "Show approvals and mentions in the bar.",
                        control: SettingsControls.InlineToggle(children, state.Variables, "bar-notifications", "Show notifications in the bar", state.ShowOsBarNotifications, Sends(new SettingsSetToggle("bar-notifications", state.ShowOsBarNotifications)))),
                    SettingRow("desktop:bar-compute", "Tokens and compute",
                        "Show today's token count and spend in the bar.",
                        control: SettingsControls.InlineToggle(children, state.Variables, "bar-compute", "Show tokens and compute in the bar", state.ShowOsBarComputeMeter, Sends(new SettingsSetToggle("bar-compute", state.ShowOsBarComputeMeter)))),
                    SettingRow("desktop:bar-clock", "Clock and schedule",
                        "Show the clock and the next schedule item in the bar.",
                        control: SettingsControls.InlineToggle(children, state.Variables, "bar-clock", "Show the clock and schedule in the bar", state.ShowOsBarClock, Sends(new SettingsSetToggle("bar-clock", state.ShowOsBarClock)))),
                ]),
            ],
            line: "Your desktop, the Dock and what the bar shows.");

    public static Node RenderDevicesSection(DevicesSettingsState state, SettingsChildren children) =>
        state.IsCloudTopology
            ? RenderCloudConnectedDevicesPage(state)
            : RenderDesktopCloudPairingPage(state, children);

    private static Node RenderDesktopCloudPairingPage(DevicesSettingsState state, SettingsChildren children)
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

        var pairingRows = new List<Node>
        {
            SettingRow("devices:status", "Cloud link status",
                state.DeviceLinkLastContactedAt is { } lastSeen ? $"Last heartbeat  ·  {lastSeen.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC" : null,
                control: StatusPill(statusKind, statusLabel),
                below: HStack(Space.Sm, capabilityPills)),
        };

        if (!string.IsNullOrWhiteSpace(state.PendingEnrollmentServerOrigin))
        {
            pairingRows.Add(SettingRow("devices:pending-enrollment", "Confirm cloud link",
                "A browser handoff requested linking this PC. Verify the server address before confirming.",
                below: VStack(Space.Sm)[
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
            pairingRows.Add(Banner(
                state.DevicePairingFeedbackIsError ? "Pairing notice" : "Device pairing",
                state.DevicePairingFeedback!,
                tone: state.DevicePairingFeedbackIsError ? "error" : "info"));
        }

        pairingRows.Add(SettingRow("devices:actions", "Pairing actions",
            below: HStack(Space.Sm)[
                PrimaryButton("Connect in browser", "external-link")
                    .Key("settings:devices:connect-browser")
                    .Small()
                    .Sends(new SettingsLaunchBrowserPairing(state.CloudLinkUrl)),
                Button("Copy browser link", "copy")
                    .Key("settings:devices:copy-browser-link")
                    .Small()
                    .WithIntent(IntentKind.Copy, browserLinkUrl),
                Button(state.ShowManualPairingForm ? "Hide pairing code" : "Enter pairing code", Icons.KeyRound)
                    .Key("settings:devices:toggle-manual-code")
                    .Small()
                    .Sends(new SettingsToggleManualPairing()),
                Button("Refresh devices", "refresh-cw")
                    .Key("settings:devices:refresh")
                    .Small()
                    .Sends(new SettingsRefreshDevices()),
                linked
                    ? DangerButton("Disconnect PC", "log-out")
                        .Key("settings:devices:disconnect")
                        .Small()
                        .Sends(new SettingsDisconnectDevice())
                        .ToNode()
                    : null
            ]));

        if (state.ShowManualPairingForm)
        {
            pairingRows.Add(SettingRow("devices:manual-form", "Manual pairing code",
                below: SettingsControls.PairDeviceForm(children, state)));
        }

        return SettingsPage(
            "devices",
            "Connect this PC to IntoChat Cloud",
            [
                SettingsSection("cloud-pairing", "Cloud pairing", [.. pairingRows]),
                SettingsSection("pc-access", "PC resource access",
                [
                    SettingRow("devices:consent-code", "Run code on this PC",
                        below: SettingsControls.ConsentRow(children, state.Variables, SettingsControls.AllowClientCodeSandbox, "Run code on this PC", state.AllowClientCodeSandbox)),
                    SettingRow("devices:consent-folders", "Shared folders",
                        below: SettingsControls.ConsentRow(children, state.Variables, SettingsControls.AllowWindowsFolderGateway, "Shared folders", state.AllowWindowsFolderGateway)),
                    SettingRow("devices:consent-console", "Interactive shell",
                        below: SettingsControls.ConsentRow(children, state.Variables, SettingsControls.AllowConsole, "Interactive shell", state.AllowConsole, tag: "Person only")),
                    SettingRow("devices:consent-engineering", "Self-improving engineering on this PC",
                        below: SettingsControls.ConsentRow(children, state.Variables, SettingsControls.AllowConnectedEngineering, "Self-improving engineering on this PC", state.AllowConnectedEngineering, tag: "Desktop only")),
                    SettingRow("devices:allow-lan-mobile", "Allow LAN / Mobile access",
                        "Listen on your local network (0.0.0.0) with paired authentication so Flutter mobile clients can connect.",
                        below: SettingsControls.ConsentRow(children, state.Variables, SettingsControls.AllowLanMobile, "Allow LAN / Mobile access", state.AllowLanMobile, tag: "Restart required")),
                ]),
            ],
            line: "Link this Windows PC to your IntoChat Cloud brain for sandboxed code execution and consented PC access.",
            backLabel: "Back to General",
            back: Sends(new SettingsNavigate("general")));
    }

    private static Node RenderCloudConnectedDevicesPage(DevicesSettingsState state)
    {
        var devices = state.EnrolledDevices ?? [];
        var sectionRows = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.DevicePairingFeedback))
        {
            sectionRows.Add(Banner(
                state.DevicePairingFeedbackIsError ? "Enrollment notice" : "Connected devices",
                state.DevicePairingFeedback!,
                tone: state.DevicePairingFeedbackIsError ? "error" : "info"));
        }

        sectionRows.Add(SettingRow("devices:cloud-actions", "Enrollment",
            below: HStack(Space.Sm)[
                PrimaryButton("Link new PC", Icons.Plus)
                    .Key("settings:devices:mint-code")
                    .Small()
                    .Sends(new SettingsMintEnrollmentCode(state.CloudLinkUrl)),
                Button("Refresh devices", "refresh-cw")
                    .Key("settings:devices:refresh")
                    .Small()
                    .Sends(new SettingsRefreshDevices()),
                !string.IsNullOrWhiteSpace(state.MintedEnrollmentCode)
                    ? Button("Copy code", "copy")
                        .Key("settings:devices:copy-code")
                        .Small()
                        .WithIntent(IntentKind.Copy, state.MintedEnrollmentCode!)
                        .ToNode()
                    : null,
                !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri)
                    ? Button("Copy handoff link", "copy")
                        .Key("settings:devices:copy-handoff")
                        .Small()
                        .WithIntent(IntentKind.Copy, state.MintedEnrollmentHandoffUri!)
                        .ToNode()
                    : null
            ]));

        if (!string.IsNullOrWhiteSpace(state.MintedEnrollmentCode))
        {
            sectionRows.Add(SettingRow("devices:minted-code", "New pairing code",
                state.MintedEnrollmentExpiresAt is { } exp ? $"Expires {exp.UtcDateTime:yyyy-MM-dd HH:mm} UTC" : "Short-lived single-use code",
                below: VStack(Space.Xs)[
                    Text($"Code  ·  {state.MintedEnrollmentCode}").Tabular(),
                    !string.IsNullOrWhiteSpace(state.MintedEnrollmentHandoffUri)
                        ? MutedText($"Handoff link  ·  {state.MintedEnrollmentHandoffUri}").Tabular().ToNode()
                        : null
                ]));
        }

        var deviceRows = new List<Node>();
        foreach (var device in devices)
        {
            var caps = (device.AdvertisedCapabilities ?? [])
                .Select(cap => (Node)new TagPill(FormatCapabilityLabel(cap), "neutral", IconForCapability(cap)))
                .ToArray();
            var lastSeen = device.LastHeartbeatAt is { } hb ? $"Last seen  ·  {hb.UtcDateTime:HH:mm:ss} UTC" : null;
            deviceRows.Add(SettingRow(
                $"devices:enrolled:{device.MachineId}",
                device.DeviceName,
                lastSeen,
                control: HStack(Space.Sm)[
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
                below: caps.Length > 0 ? HStack(Space.Sm, caps).ToNode() : null));
        }

        if (deviceRows.Count == 0)
        {
            deviceRows.Add(Empty("No connected PCs yet", "Link your Windows PC to run code and access shared folders from this cloud brain."));
        }

        return SettingsPage(
            "devices",
            "Connected devices",
            [
                SettingsSection("enrollment", "Link a device", [.. sectionRows]),
                SettingsSection("enrolled", "Enrolled PCs", [.. deviceRows]),
            ],
            line: "Manage paired Windows PCs enrolled in this cloud brain and inspect their live capabilities.",
            backLabel: "Back to General",
            back: Sends(new SettingsNavigate("general")));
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
