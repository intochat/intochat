using DigitalBrain.UI;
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
    public static Node RenderProfileSection(GeneralAppearanceState state, SettingsChildren children)
    {
        var handleDisplay = string.IsNullOrWhiteSpace(state.Handle) ? "@user" : $"@{state.Handle.TrimStart('@')}";
        var accountDisplay = string.IsNullOrWhiteSpace(state.AccountId) ? "owner" : state.AccountId;
        var brainDisplay = string.IsNullOrWhiteSpace(state.BrainId) ? accountDisplay : state.BrainId;
        var bioDisplay = string.IsNullOrWhiteSpace(state.Bio) ? "No bio set yet." : state.Bio;
        var avatarDisplay = string.IsNullOrWhiteSpace(state.AvatarUrl) ? "Initials avatar (no custom photo URL set)" : state.AvatarUrl;

        return SettingsPage(
            "profile",
            "Account & Profile",
            [
                SettingsSection("identity", "Verified Brain Identity",
                [
                    SettingRow("profile:display-name", state.DisplayName, $"{handleDisplay}  ·  {bioDisplay}",
                        control: StatusPill(StatusKind.Done, "Personal Brain · Saved")),
                    SettingRow("profile:account-id", "Account & Brain ID", $"Account: {accountDisplay}  ·  Brain: {brainDisplay}",
                        control: Text(handleDisplay).Muted()),
                    SettingRow("profile:social-counts", "Friends & Posts", $"{state.FriendCount} connected friend(s)  ·  {state.PostCount} published post(s)",
                        control: Button("Manage Friends & Team →", "users")
                            .Key("settings:profile:open-team")
                            .Small()
                            .Sends(new SettingsNavigate("team"))),
                ], description: "Your active brain identity, public handle, and social summary"),
                SettingsSection("edit-profile", "Edit Personal Profile",
                [
                    SettingRow("profile:form", "Profile details", "Your display name, @handle, avatar photo URL, and bio sync across the OS bar, Chat, Friends, and /@handle.",
                        below: SettingsControls.PersonalProfileForm(children, state)),
                    Table(
                        "Active profile summary",
                        ["Field", "Value"],
                        [
                            ["Display name", state.DisplayName],
                            ["Public handle", handleDisplay],
                            ["Avatar picture", avatarDisplay],
                            ["Bio", bioDisplay],
                            ["Account ID", accountDisplay],
                            ["Brain ID", brainDisplay],
                        ]),
                ], description: "Update how you appear to Ino, friends, and shared rooms"),
            ],
            line: "Verify your account identity, update your picture, handle, and bio, and inspect friends & posts.");
    }

    public static Node RenderGeneralSection(GeneralAppearanceState state, SettingsChildren children) =>
        SettingsPage(
            "general",
            "General",
            [
                SettingsSection("overview", "Overview",
                [
                    SettingRow("general:preset", "Active UI identity", state.BarLayout, control: Text(state.StylePreset).Muted()),
                    SettingRow("general:model", "Default brain model", "Local + cloud", control: Text(state.DefaultModel).Muted()),
                    SettingRow("general:mode", "Appearance mode", state.DesktopTone, control: Text(state.ThemeMode).Muted()),
                ]),
                SettingsSection("appearance", "Appearance & Regional Preferences",
                [
                    SettingRow("general:theme-mode", "Appearance mode", "Light, dark, or follow system.",
                        below: SettingsControls.ComboBox(children, state.Variables, SettingsControls.ThemeMode, "Appearance mode", state.ThemeMode,
                        [
                            new ComboBoxOption("light", "Light"),
                            new ComboBoxOption("dark", "Dark"),
                            new ComboBoxOption("auto", "Auto (follow system)"),
                        ])),
                    SettingRow("general:style-preset", "Style preset", "Choose how IntoChat looks.",
                        below: HStack(Space.Sm)[
                            SettingsViewRenderer.PrefButton(state, "pref-fluent-acrylic", "Fluent Acrylic", state.StylePreset == "fluent-acrylic", preset: "fluent-acrylic"),
                            SettingsViewRenderer.PrefButton(state, "pref-spatial-glass", "Spatial Glass", state.StylePreset == "spatial-glass", preset: "spatial-glass"),
                            SettingsViewRenderer.PrefButton(state, "pref-cyber-synaptic", "Cyber Synaptic", state.StylePreset == "cyber-synaptic", preset: "cyber-synaptic"),
                            SettingsViewRenderer.PrefButton(state, "pref-warm-paper", "Warm Paper", state.StylePreset == "warm-paper", preset: "warm-paper"),
                            SettingsViewRenderer.PrefButton(state, "pref-midnight", "Midnight", state.StylePreset == "midnight", preset: "midnight"),
                            SettingsViewRenderer.PrefButton(state, "pref-nordic", "Nordic", state.StylePreset == "nordic", preset: "nordic")
                        ]),
                    SettingRow("general:regional-form", "Regional settings", "Display name, language, time zone, and date format.",
                        below: SettingsControls.RegionalForm(children, state)),
                    Table(
                        "Regional settings",
                        ["Setting", "Active value"],
                        [
                            ["Display name", state.DisplayName],
                            ["Language", state.Language],
                            ["Time zone", state.TimeZone],
                            ["Date format", state.DateFormat],
                            ["Desktop tone", state.DesktopTone],
                        ]),
                ], description: "How IntoChat looks and formats dates for you"),
            ],
            line: "How IntoChat looks and formats dates for you.");

    public static Node RenderDesktopSection(GeneralAppearanceState state, SettingsChildren children) =>
        SettingsPage(
            "desktop",
            "Desktop & Dock",
            [
                SettingsSection("canvas", "Desktop canvas tone",
                [
                    SettingRow("desktop:tone", "Surface tone", "Choose the warm paper or deep ink surface behind windows.",
                        below: HStack(Space.Sm)[
                            SettingsViewRenderer.PrefButton(state, "tone-cream", "Cream", state.DesktopTone == "cream", themeMode: state.ThemeMode, desktopTone: "cream"),
                            SettingsViewRenderer.PrefButton(state, "tone-sand", "Sand", state.DesktopTone == "sand", themeMode: state.ThemeMode, desktopTone: "sand"),
                            SettingsViewRenderer.PrefButton(state, "tone-peat", "Peat", state.DesktopTone == "peat", themeMode: state.ThemeMode, desktopTone: "peat"),
                            SettingsViewRenderer.PrefButton(state, "tone-ink", "Ink", state.DesktopTone == "ink", themeMode: state.ThemeMode, desktopTone: "ink")
                        ]),
                    SettingRow("desktop:bar-layout", "OS bar layout", "Adaptive bar placement and style.",
                        below: SettingsControls.ComboBox(children, state.Variables, SettingsControls.BarLayout, "OS bar layout", state.BarLayout,
                        [
                            new ComboBoxOption("floating-glass", "Floating Glass"),
                            new ComboBoxOption("compact-pill", "Compact Pill"),
                            new ComboBoxOption("classic-bottom", "Classic Bottom"),
                        ])),
                ]),
                SettingsSection("indicators", "OS bar indicators",
                [
                    SettingRow("desktop:bar-notifications", "Notifications badge",
                        below: SettingsControls.ToggleSwitch(children, state.Variables, "bar-notifications", "Show notifications badge in OS bar", state.ShowOsBarNotifications, Sends(new SettingsSetToggle("bar-notifications", state.ShowOsBarNotifications)))),
                    SettingRow("desktop:bar-compute", "Live token & compute meter",
                        below: SettingsControls.ToggleSwitch(children, state.Variables, "bar-compute", "Show live token & compute meter in OS bar", state.ShowOsBarComputeMeter, Sends(new SettingsSetToggle("bar-compute", state.ShowOsBarComputeMeter)))),
                    SettingRow("desktop:bar-clock", "Clock & schedule calendar",
                        below: SettingsControls.ToggleSwitch(children, state.Variables, "bar-clock", "Show clock & schedule calendar in OS bar", state.ShowOsBarClock, Sends(new SettingsSetToggle("bar-clock", state.ShowOsBarClock)))),
                ]),
            ],
            line: "Ambient canvas tone, adaptive bar layout, and status indicators.");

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
