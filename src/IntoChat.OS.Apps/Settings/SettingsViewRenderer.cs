using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Thin shell renderer for <see cref="SettingsApp"/>: owns <see cref="RenderRoot"/>,
/// navigation sidebar, header/breadcrumb bar, modal sheet overlay, and mounts the active
/// bounded-context child sub-screen.
/// </summary>
internal static class SettingsViewRenderer
{
    public static Node RenderRoot(
        SettingsAppState state,
        Node activeSubScreen,
        Rejected? lastRejection = null,
        Func<string, FormProps, Node>? form = null)
    {
        var section = SettingsAppState.NormalizeSection(state.Section);

        var sidebar = BuildSidebar(state, section);
        var contentChildren = new List<Node?>
        {
            lastRejection is not null
                ? Banner("Invalid setting value", string.Join(" ", lastRejection.Messages), tone: "error")
                : null,
            !string.IsNullOrEmpty(state.Sheet)
                ? RenderModalSheet(state, state.Sheet!, form)
                : null,
            activeSubScreen,
        };

        // The page says where you are (its title and back link); the window says "Settings". No breadcrumb or status line on top.
        // Settings is a control panel, not a split workspace: the section list is fixed and the
        // body is the only pane. No resize sash, no collapse toggle.
        return AppShell(
            key: "settings-shell",
            sidebar: sidebar,
            body: VStack(Space.Md, contentChildren.ToArray()),
            toolbar: null,
            transition: state.ActiveTransition,
            sidebarResizable: false,
            paneToggles: false);
    }

    private static Node BuildSidebar(SettingsAppState state, string activeSection)
    {
        var filtered = SettingsAppState.FilterSections(state.SearchQuery);
        // Searching filters as you type: one field, no Search button.
        var nodes = new List<Node?>
        {
            SearchField("Search settings")
                .Key(SettingsControls.Search)
                .NoLabel()
                .Value(state.SearchQuery)
                .SendsOnChange(Sends(new SettingsFilter()))
                .ToNode(),
        };

        if (filtered.Count == 0)
        {
            nodes.Add(Empty(
                "No matching sections",
                $"Nothing matched '{state.SearchQuery}'.",
                PrimaryButton("Show all sections")
                    .Key("settings:empty-reset")
                    .Sends(new SettingsClearSearch())));
            return VStack(Space.Sm, nodes.ToArray());
        }

        nodes.AddRange(filtered
            .Where(static e => e.SectionId != "danger")
            .Select(entry => (Node?)NavItem(
                $"nav-{entry.SectionId}",
                entry.Title,
                entry.Icon,
                $"navigate:{entry.SectionId}",
                selected: activeSection == entry.SectionId,
                command: Sends(new SettingsNavigate(entry.SectionId)))));

        if (filtered.FirstOrDefault(static e => e.SectionId == "danger") is { } dangerEntry)
        {
            nodes.Add(Divider());
            nodes.Add(NavItem(
                "nav-danger",
                dangerEntry.Title,
                dangerEntry.Icon,
                "navigate:danger",
                selected: activeSection == "danger",
                command: Sends(new SettingsNavigate("danger"))));
        }

        return VStack(Space.Sm, nodes.ToArray());
    }

    private static Node RenderModalSheet(SettingsAppState state, string sheet, Func<string, FormProps, Node>? form)
    {
        var (detail, formProps, extraActions) = DescribeModalSheet(sheet);
        var dismiss = GhostButton("Dismiss", "x").Key("settings:close-sheet").Small().Sends(new SettingsNavigate(state.Section, state.SubPage, "")).ToNode();
        Node?[] actions = extraActions is { Length: > 0 } ? [.. extraActions, dismiss] : [dismiss];
        return Card(SheetTitle(sheet))
            .Style(OsMixStyles.Card(elevated: true))[
            VStack(Space.Sm, Text(detail), form?.Invoke(SettingsControls.SheetFormKey(sheet), formProps), HStack(Space.Sm, actions))
        ];
    }

    private static string SheetTitle(string sheet) => sheet switch
    {
        "install-link" => "Install a Smart App",
        "add-connection" or "google-drive" or "google_drive" => "Add a connection",
        "ollama-config" => "Local model server",
        "invite" => "Invite a teammate",
        "export-archive" => "Backup and restore",
        "confirm-delete" => "Reset this brain",
        "conflict" => "File name conflicts",
        _ => "Settings",
    };

    private static (string Detail, FormProps Form, Node[]? ExtraActions) DescribeModalSheet(string sheet)
    {
        var onSubmit = Sends(new SettingsSubmitSheet(sheet));
        return sheet switch
        {
            "install-link" => (
                "Paste a verified Smart App link (https://intochat.app/a/...) to inspect its manifest and install.",
                new FormProps(
                    [new FormInput("link", "Smart App link", Placeholder: "https://intochat.app/a/...", MaxLength: 512)],
                    "Inspect & install",
                    AutomationName: "Install Smart App from link",
                    OnSubmit: onSubmit),
                null),

            "add-connection" or "google-drive" or "google_drive" => (
                "Authorize an OAuth 2.0 or token-based integration through the zero-leakage Capability Broker.",
                new FormProps(
                    [
                        new FormInput(
                            "connectorId",
                            "Connector",
                            Value: sheet is "google-drive" or "google_drive" ? "google-drive" : "",
                            Placeholder: "google-drive, github, gmail, salesforce",
                            MaxLength: 64),
                        new FormInput("connectionId", "Connection slug", Value: "main", Placeholder: "main", MaxLength: 64),
                    ],
                    "Connect integration",
                    AutomationName: "Connect integration",
                    OnSubmit: onSubmit),
                sheet is "google-drive" or "google_drive"
                    ? [
                        PrimaryButton("Open OAuth sign-in", "external-link")
                            .Key("settings:sheet:oauth-launch")
                            .Small()
                            .WithIntent(IntentKind.OpenWindow, "/connections/login/google-drive")
                            .ToNode(),
                    ]
                    : null),

            "ollama-config" => (
                $"Configure local Ollama or LM Studio server endpoint ({IntoChatOSNames.LocalOllamaEndpoint}) and reasoning effort.",
                new FormProps(
                    [
                        new FormInput("endpoint", "Local server endpoint", Value: IntoChatOSNames.LocalOllamaEndpoint, Placeholder: IntoChatOSNames.LocalOllamaEndpoint, MaxLength: 256),
                        new FormInput("reasoningEffort", "Reasoning effort", Value: "medium", Placeholder: "default, none, low, medium, high", MaxLength: 24),
                    ],
                    "Save endpoint",
                    AutomationName: "Configure local model endpoint",
                    OnSubmit: onSubmit),
                null),

            "invite" => (
                "Invite a teammate to this brain and assign Member or Guest permissions.",
                new FormProps(
                    [
                        new FormInput("handle", "Teammate @handle", Placeholder: "@teammate", MaxLength: 33),
                        new FormInput("role", "Role (Member or Guest)", Value: "Member", Placeholder: "Member", MaxLength: 24),
                    ],
                    "Send invite",
                    AutomationName: "Invite teammate",
                    OnSubmit: onSubmit),
                null),

            "export-archive" => (
                "Export a portable JSON archive of this brain's settings, profile, and deployed Synapse units, or restore from JSON.",
                new FormProps(
                    [new FormInput("archiveJson", "Restore archive JSON (optional)", FormFieldKind.Multiline, Placeholder: "Paste portable brain archive JSON…", MaxLength: 262_144)],
                    "Restore archive",
                    AutomationName: "Restore brain archive",
                    OnSubmit: onSubmit),
                [
                    PrimaryButton("Export fresh archive", "download")
                        .Key("settings:sheet:export-now")
                        .Small()
                        .Sends(new SettingsExportBrain())
                        .ToNode(),
                ]),

            "confirm-delete" => (
                "Two-step confirmation required: type RESET to confirm resetting this brain and revoking active sessions.",
                new FormProps(
                    [new FormInput("confirmation", "Type RESET to confirm", Placeholder: "RESET", MaxLength: 16)],
                    "Confirm reset",
                    AutomationName: "Confirm brain reset",
                    OnSubmit: onSubmit),
                null),

            "conflict" => (
                "Choose how Files resolves conflicting names during uploads and moves.",
                new FormProps(
                    [new FormInput("policy", "Conflict policy (fail, rename, overwrite)", Value: "fail", Placeholder: "fail, rename, or overwrite", MaxLength: 24)],
                    "Save conflict policy",
                    AutomationName: "File conflict policy",
                    OnSubmit: onSubmit),
                [
                    Button("Fail on conflict", "shield-alert").Key("settings:sheet:conflict-fail").Small().Sends(new SettingsSetConflictPolicy("fail")).ToNode(),
                    Button("Keep both (rename)", "copy").Key("settings:sheet:conflict-rename").Small().Sends(new SettingsSetConflictPolicy("rename")).ToNode(),
                    Button("Replace existing", "refresh-cw").Key("settings:sheet:conflict-overwrite").Small().Sends(new SettingsSetConflictPolicy("overwrite")).ToNode(),
                ]),

            _ => (
                $"Configure {sheet} settings.",
                new FormProps(
                    [new FormInput("value", "Value", Placeholder: $"Enter value for {sheet}…", MaxLength: 256)],
                    "Apply",
                    AutomationName: $"Configure {sheet}",
                    OnSubmit: onSubmit),
                null),
        };
    }

    internal static Node DetailSubPage(
        string surfaceTitle,
        string heading,
        string subtitle,
        IReadOnlyList<IReadOnlyList<string>> rows,
        string backId,
        string backLabel) =>
        SettingsPage(
            $"detail-{backId}",
            heading,
            [
                SettingsSection("details", surfaceTitle,
                [
                    Table(heading, ["Property", "Value"], rows),
                ]),
            ],
            line: subtitle,
            backLabel: backLabel,
            back: Sends(new SettingsGoBack()));

    internal static SettingsSavePreferences PrefSave(
        GeneralAppearanceState state,
        string? theme = null,
        string? model = null,
        string? preset = null,
        string? barLayout = null,
        string? themeMode = null,
        string? desktopTone = null)
    {
        var styled = preset != null || barLayout != null || themeMode != null || desktopTone != null;
        var moded = themeMode != null || desktopTone != null;
        return new SettingsSavePreferences(
            DisplayName: state.DisplayName,
            Theme: theme ?? state.Theme,
            DefaultModel: model,
            StylePreset: styled ? preset ?? state.StylePreset : null,
            BarLayout: styled ? barLayout ?? state.BarLayout : null,
            ThemeMode: moded ? themeMode ?? state.ThemeMode : null,
            DesktopTone: desktopTone);
    }

    internal static Node PrefButton(
        GeneralAppearanceState state,
        string id,
        string label,
        bool selected,
        string? theme = null,
        string? model = null,
        string? preset = null,
        string? barLayout = null,
        string? themeMode = null,
        string? desktopTone = null,
        string? icon = null) =>
        (selected ? PrimaryButton(label, icon) : Button(label, icon))
            .Key(id)
            .Small()
            .Style(OsMixStyles.FilterPill(selected))
            .Sends(PrefSave(state, theme, model, preset, barLayout, themeMode, desktopTone))
            .ToNode();
}
