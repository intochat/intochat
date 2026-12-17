using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>The state one Settings section needs to render its page. Sections do not see the whole Settings aggregate.</summary>
internal sealed record SettingsContext(
    SettingsAppState App,
    GeneralAppearanceState General,
    SettingsChildren Children);

/// <summary>What a Settings section needs to draw its controlled UI widget neurons.</summary>
internal sealed record SettingsChildren(
    Func<string, ToggleSwitchProps, Node> ToggleSwitch,
    Func<string, ComboBoxProps, Node> ComboBox,
    Func<string, FormProps, Node> Form,
    Func<string, CheckBoxProps, Node> CheckBox);

/// <summary>One bounded Settings page. A section owns its own read model and command vocabulary.</summary>
internal interface ISettingsSection
{
    IReadOnlyList<string> Pages { get; }
    Node Render(string pageId, SettingsContext context);
}

/// <summary>The registry behind Settings navigation. SettingsApp never switches on a page id.</summary>
internal sealed class SettingsHost(IReadOnlyList<ISettingsSection> sections)
{
    public static SettingsHost Default { get; } = new([
        new AppearanceSection(),
        new DevicesSection(),
        new AppsSection(),
        new ConnectionsSection(),
        new AiSection(),
        new VaultSection(),
        new DataSection(),
        new WorkspaceSection(),
        new DangerSection(),
    ]);

    public Node? Render(string pageId, SettingsContext context)
    {
        foreach (var section in sections)
        {
            if (section.Pages.Contains(pageId, StringComparer.OrdinalIgnoreCase))
            {
                return section.Render(pageId, context);
            }
        }

        return null;
    }
}

/// <summary>The data one section returns. The renderer owns the page anatomy, so a page never hand-builds one.</summary>
internal sealed record SettingsPageModel(
    string Id,
    string Title,
    string? Subtitle,
    IReadOnlyList<SettingsGroupModel> Groups,
    string? BackLabel = null,
    Func<SettingsContext, Command?>? Back = null,
    Func<SettingsContext, Node?>? Trailing = null,
    bool Danger = false,
    IReadOnlyList<SettingsCustomField>? Leading = null);

internal sealed record SettingsGroupModel(
    string Id,
    string Title,
    IReadOnlyList<SettingsRowModel> Rows,
    string? Description = null,
    Func<SettingsContext, Node?>? Trailing = null);

internal sealed record SettingsRowModel(
    string Id,
    string Label,
    string? Detail = null,
    Func<SettingsContext, Node?>? Control = null,
    Func<SettingsContext, Node?>? Below = null,
    string? Tag = null,
    string? Icon = null,
    SettingsCustomField? Custom = null);

/// <summary>A typed escape hatch for a page child that is not a setting row: a banner, a table or an approval card.</summary>
internal sealed record SettingsCustomField(Func<SettingsContext, Node> Render);

/// <summary>The one page renderer for descriptor-driven sections.</summary>
internal static class SettingsPageRenderer
{
    public static Node Render(SettingsPageModel page, SettingsContext context)
    {
        ArgumentNullException.ThrowIfNull(page);
        return SettingsPage(
            page.Id,
            page.Title,
            [
                .. (page.Leading ?? []).Select(field => field.Render(context)),
                .. page.Groups.Select(group => SettingsSection(
                    group.Id,
                    group.Title,
                    [
                        .. group.Rows.Select(row => row.Custom is { } custom
                            ? custom.Render(context)
                            : SettingRow(
                                row.Id,
                                row.Label,
                                row.Detail,
                                control: row.Control?.Invoke(context),
                                below: row.Below?.Invoke(context),
                                icon: row.Icon,
                                tag: row.Tag))
                    ],
                    trailing: group.Trailing?.Invoke(context),
                    description: group.Description))
            ],
            line: page.Subtitle,
            backLabel: page.BackLabel,
            back: page.Back?.Invoke(context),
            trailing: page.Trailing?.Invoke(context),
            danger: page.Danger);
    }
}

/// <summary>The shell around every Settings page: the fixed section list, the search field and the modal sheets.</summary>
internal static class SettingsShell
{
    public static Node Render(
        SettingsAppState state,
        Node activeSubScreen,
        Rejected? lastRejection,
        SettingsChildren children)
    {
        var section = SettingsAppState.NormalizeSection(state.Section);

        var contentChildren = new List<Node?>
        {
            lastRejection is not null
                ? ErrorBoundaryCard(
                    "Could not apply setting",
                    string.Join(" ", lastRejection.Messages),
                    detail: $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                    automationName: "Settings validation error")
                : null,
            !string.IsNullOrEmpty(state.Sheet)
                ? RenderModalSheet(state, state.Sheet!, children.Form)
                : null,
            activeSubScreen,
        };

        return AppShell(
            key: "settings-shell",
            sidebar: BuildSidebar(state, section),
            body: VStack(Space.Md, contentChildren.ToArray()),
            toolbar: BuildHeaderToolbar(state, section),
            transition: state.ActiveTransition,
            sidebarResizable: false,
            paneToggles: false);
    }

    private static Node BuildHeaderToolbar(SettingsAppState state, string activeSection)
    {
        var sectionEntry = SettingsApp.SearchIndex.FirstOrDefault(e => string.Equals(e.SectionId, activeSection, StringComparison.OrdinalIgnoreCase));
        var sectionTitle = sectionEntry?.Title ?? activeSection;
        var crumbs = new List<Node?>
        {
            GhostButton("Settings", "sliders-horizontal")
                .Key("settings:crumb-root")
                .Small()
                .Sends(new SettingsNavigate("general"))
                .ToNode(),
            GhostButton(sectionTitle, sectionEntry?.Icon)
                .Key($"settings:crumb-{activeSection}")
                .Small()
                .Sends(new SettingsNavigate(activeSection))
                .ToNode(),
        };
        if (!string.IsNullOrWhiteSpace(state.SubPage))
        {
            crumbs.Add(MutedText(state.SubPage).ToNode());
        }

        var actions = new List<Node>();
        if (state.CanGoBack)
        {
            actions.Add(SoftButton("Back", "arrow-left")
                .Key("settings:nav-back")
                .Small()
                .Sends(new SettingsGoBack())
                .ToNode());
        }

        if (!string.IsNullOrWhiteSpace(state.SearchQuery))
        {
            actions.Add(GhostButton("Clear filter", "x")
                .Key("settings:clear-filter")
                .Small()
                .Sends(new SettingsClearSearch())
                .ToNode());
        }

        return HStack(Space.Sm)[
            Breadcrumb([.. crumbs]),
            FlexSpacer(),
            actions.Count > 0
                ? OverflowSafeActionRow(actions, maxVisible: 2, automationName: "Settings navigation actions")
                : null
        ];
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
        Node[] actions = extraActions is { Length: > 0 } ? [.. extraActions, dismiss] : [dismiss];
        return Card(SheetTitle(sheet))
            .Style(OsMixStyles.Card(elevated: true))[
            VStack(Space.Sm, Text(detail), form?.Invoke(SettingsControls.SheetFormKey(sheet), formProps), OverflowSafeActionRow(actions, maxVisible: 3, automationName: $"{SheetTitle(sheet)} actions"))
        ];
    }

    private static string SheetTitle(string sheet) => sheet switch
    {
        "install-link" => "Install a Smart App",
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
                [
                    DangerPrimaryButton("Reset brain now", Icons.Trash2)
                        .Key("settings:sheet:confirm-delete-cta")
                        .Small()
                        .Sends(new SettingsSubmitSheet("confirm-delete", new Dictionary<string, string> { ["confirmation"] = "RESET" }))
                        .ToNode(),
                ]),

            "conflict" => (
                "Choose how Files resolves conflicting names during uploads and moves.",
                new FormProps(
                    [new FormInput("policy", "Conflict policy (fail, rename, overwrite)", Value: "fail", Placeholder: "fail, rename, or overwrite", MaxLength: 24)],
                    "Save conflict policy",
                    AutomationName: "File conflict policy",
                    OnSubmit: onSubmit),
                [
                    SoftButton("Fail on conflict", "shield-alert").Key("settings:sheet:conflict-fail").Small().Sends(new SettingsSetConflictPolicy("fail")).ToNode(),
                    SoftButton("Keep both (rename)", "copy").Key("settings:sheet:conflict-rename").Small().Sends(new SettingsSetConflictPolicy("rename")).ToNode(),
                    SoftButton("Replace existing", "refresh-cw").Key("settings:sheet:conflict-overwrite").Small().Sends(new SettingsSetConflictPolicy("overwrite")).ToNode(),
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
}
