using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>The state one Settings section needs to render its page. Sections do not see the whole Settings aggregate.</summary>
internal sealed record SettingsContext(
    SettingsAppState App,
    GeneralAppearanceState General,
    SettingsChildren Children,
    SettingsTurn? Turn = null,
    IAppearanceSettings? Appearance = null)
{
    public DateTimeOffset Now => Turn?.Time.GetUtcNow() ?? DateTimeOffset.UtcNow;
}

/// <summary>One bounded Settings page. A section owns its own read model and command vocabulary.</summary>
internal interface ISettingsSection
{
    string Id { get; }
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
        new WorkspaceSection(),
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

/// <summary>Adapter for the Devices page until its own domain exposes a descriptor model.</summary>
internal sealed class DevicesSection : ISettingsSection
{
    public string Id => "devices";
    public IReadOnlyList<string> Pages => ["devices"];
    public Node Render(string pageId, SettingsContext context) =>
        SettingsGeneralAndDevicesView.RenderDevicesSection(context.App.Devices, context.Children);
}

/// <summary>Adapter for the Apps pages until the domain exposes a descriptor model.</summary>
internal sealed class AppsSection : ISettingsSection
{
    public string Id => "apps";
    public IReadOnlyList<string> Pages => ["apps"];
    public Node Render(string pageId, SettingsContext context) =>
        AppsSettingsView.Render(context.App.Apps with { Section = "apps", SubPage = context.App.SubPage }, context.Children);
}

/// <summary>Adapter for Connections and Files.</summary>
internal sealed class ConnectionsSection : ISettingsSection
{
    public string Id => "connections";
    public IReadOnlyList<string> Pages => ["connections", "files"];
    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "files" => SettingsConnectionsAndKeysView.RenderFilesSection(context.App.Connections with { Section = pageId, SubPage = context.App.SubPage }),
        _ => SettingsConnectionsAndKeysView.RenderConnectionsSection(
            context.App.Connections with { Section = pageId, SubPage = context.App.SubPage }, context.App.SubPage, context.Children),
    };
}

/// <summary>Adapter for AI, Billing and API keys until their domains expose descriptor models.</summary>
internal sealed class AiSection : ISettingsSection
{
    public string Id => "ai";
    public IReadOnlyList<string> Pages => ["models", "billing", "keys"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "billing" => SettingsWorkspaceAndSystemView.RenderBillingSection(context.App.Models with { Section = pageId, SubPage = context.App.SubPage }),
        "keys" => SettingsConnectionsAndKeysView.RenderKeysSection(context.App.Models with { Section = pageId, SubPage = context.App.SubPage }, context.Children),
        _ => SettingsModelsAndWebView.RenderModelsSection(context.App.Models with { Section = pageId, SubPage = context.App.SubPage }, context.App.SubPage, context.Children),
    };
}

/// <summary>Adapter for Team, Notifications, Keyboard and Variables.</summary>
internal sealed class WorkspaceSection : ISettingsSection
{
    public string Id => "workspace";
    public IReadOnlyList<string> Pages => ["team", "notifications", "keyboard", "variables"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "team" => SettingsWorkspaceAndSystemView.RenderTeamSection(context.App.Workspace with { Section = pageId, SubPage = context.App.SubPage }, context.App.SubPage, context.Children),
        "notifications" => SettingsWorkspaceAndSystemView.RenderNotificationsSection(context.App.Workspace with { Section = pageId, SubPage = context.App.SubPage }, context.Children),
        "keyboard" => SettingsWorkspaceAndSystemView.RenderKeyboardSection(),
        _ => SettingsWorkspaceAndSystemView.RenderVariablesSection(context.App.Workspace with { Section = pageId, SubPage = context.App.SubPage }),
    };
}

/// <summary>The data one section returns. The renderer owns the page anatomy, so a page never hand-builds one.</summary>
internal sealed record SettingsPageModel(
    string Id,
    string Title,
    string? Subtitle,
    IReadOnlyList<SettingsGroupModel> Groups);

internal sealed record SettingsGroupModel(
    string Id,
    string Title,
    IReadOnlyList<SettingsRowModel> Rows,
    string? Description = null);

internal sealed record SettingsRowModel(
    string Id,
    string Label,
    string? Detail = null,
    Func<SettingsContext, Node?>? Control = null,
    Func<SettingsContext, Node?>? Below = null,
    string? Tag = null,
    string? Icon = null);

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
                .. page.Groups.Select(group => SettingsSection(
                    group.Id,
                    group.Title,
                    [
                        .. group.Rows.Select(row => SettingRow(
                            row.Id,
                            row.Label,
                            row.Detail,
                            control: row.Control?.Invoke(context),
                            below: row.Below?.Invoke(context),
                            icon: row.Icon,
                            tag: row.Tag))
                    ],
                    description: group.Description))
            ],
            line: page.Subtitle);
    }
}

/// <summary>Owns General and Desktop &amp; Dock: every appearance value has one page and one aggregate.</summary>
internal sealed class AppearanceSection : ISettingsSection
{
    private static readonly (string Id, string Label)[] AccentChoices =
    [
        ("default", "Default"),
        ("cobalt", "Cobalt"),
        ("fluent-blue", "Fluent Blue"),
        ("terracotta", "Terracotta"),
        ("emerald", "Emerald"),
        ("teal", "Teal"),
        ("amber", "Amber"),
        ("crimson", "Crimson"),
        ("sage", "Sage"),
    ];

    private static readonly (string Id, string Label)[] DensityChoices =
    [
        ("compact", "Compact"),
        ("comfortable", "Comfortable"),
        ("spacious", "Spacious"),
    ];

    private static readonly (string Id, string Label)[] RadiusChoices =
    [
        ("sharp", "Sharp"),
        ("fluent", "Fluent"),
        ("pill", "Pill"),
    ];

    private static readonly (string Id, string Label)[] MotionChoices =
    [
        ("snappy", "Snappy"),
        ("spring", "Spring"),
        ("reduced", "Reduced"),
    ];

    public string Id => "appearance";

    public IReadOnlyList<string> Pages => ["general", "desktop"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "desktop" => SettingsPageRenderer.Render(DesktopPage(context), context),
        _ => SettingsPageRenderer.Render(GeneralPage(context), context),
    };

    private static SettingsPageModel GeneralPage(SettingsContext context)
    {
        var state = context.General;
        return new SettingsPageModel(
            "general",
            "General",
            "How IntoChat looks, reads and writes dates.",
            [
                new SettingsGroupModel("preferences", string.Empty,
                [
                    new SettingsRowModel("general:theme-mode", "Appearance",
                        "Light, dark, or follow your computer.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.ThemeMode, "Appearance mode", state.ThemeMode,
                            [.. SettingChoices.ThemeModes.Select(static c => new ComboBoxOption(c.Id, c.Label))]),
                        Below: _ => HStack(Space.Sm)[
                            SettingsViewRenderer.PrefButton(state, "mode-auto", "Auto", state.ThemeMode == "auto", themeMode: "auto"),
                            SettingsViewRenderer.PrefButton(state, "mode-light", "Light", state.ThemeMode == "light", themeMode: "light"),
                            SettingsViewRenderer.PrefButton(state, "mode-dark", "Dark", state.ThemeMode == "dark", themeMode: "dark")
                        ]),
                    new SettingsRowModel("general:preview", "Today",
                        $"Dates, times and the clock use {state.TimeZoneLabel}.",
                        Control: ctx => MutedText($"{state.DatePreview}  {state.TimePreview}  ·  {state.Language}").Tabular().ToNode()),
                    new SettingsRowModel("general:language", "Language", state.LanguageNote,
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.Language, "Language", state.Language,
                            ComboOptions(SettingChoices.Languages, state.Language))),
                    new SettingsRowModel("general:time-zone", "Time zone", "Used for dates, schedules and usage reports.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.TimeZoneChoice, "Time zone", state.TimeZone,
                            ComboOptions(SettingChoices.TimeZones, state.TimeZone))),
                    new SettingsRowModel("general:date-format", "Date format", "How dates appear in sessions, tables and exports.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.DateFormatChoice, "Date format", state.DateFormat,
                            ComboOptions(SettingChoices.DateFormats, state.DateFormat))),
                ]),
            ]);
    }

    private static SettingsPageModel DesktopPage(SettingsContext context)
    {
        var state = context.General;
        return new SettingsPageModel(
            "desktop",
            "Desktop & Dock",
            "Your desktop, the Dock and what the bar shows.",
            [
                new SettingsGroupModel("desktop", "Desktop",
                [
                    new SettingsRowModel("desktop:tone", "Desktop colour", "The plain colour behind your windows.",
                        Below: _ => HStack(Space.Sm)[
                            SettingsViewRenderer.PrefButton(state, "tone-cream", "Cream", state.DesktopTone == "cream", themeMode: state.ThemeMode, desktopTone: "cream"),
                            SettingsViewRenderer.PrefButton(state, "tone-sand", "Sand", state.DesktopTone == "sand", themeMode: state.ThemeMode, desktopTone: "sand"),
                            SettingsViewRenderer.PrefButton(state, "tone-peat", "Peat", state.DesktopTone == "peat", themeMode: state.ThemeMode, desktopTone: "peat"),
                            SettingsViewRenderer.PrefButton(state, "tone-ink", "Ink", state.DesktopTone == "ink", themeMode: state.ThemeMode, desktopTone: "ink")
                        ]),
                    new SettingsRowModel("desktop:style-preset", "Style", "Choose how IntoChat looks.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.StylePreset, "Style preset", state.StylePreset,
                            [.. SettingChoices.StylePresets.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                    new SettingsRowModel("desktop:bar-layout", "Bar layout", "Where the system bar and Dock sit.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.BarLayout, "Bar layout", state.BarLayout,
                            [.. SettingChoices.BarLayouts.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                ]),
                new SettingsGroupModel("appearance", "Size & motion",
                [
                    new SettingsRowModel("desktop:density", "Density", "How much space rows and controls take.",
                        Below: _ => Pills("density", DensityChoices, state.Density, "density")),
                    new SettingsRowModel("desktop:radius", "Corners", "How rounded controls and surfaces are.",
                        Below: _ => Pills("radius", RadiusChoices, state.Radius, "radius")),
                    new SettingsRowModel("desktop:motion", "Motion", "How much animation the shell uses.",
                        Below: _ => Pills("motion", MotionChoices, state.Motion, "motion")),
                    new SettingsRowModel("desktop:accent", "Accent", "The colour used for actions and focus.",
                        Below: _ => Pills("accent", AccentChoices, state.Accent, "accent")),
                ]),
                new SettingsGroupModel("bar", "Bar",
                [
                    new SettingsRowModel("desktop:bar-notifications", "Notifications",
                        "Show approvals and mentions in the bar.",
                        Control: ctx => SettingsControls.InlineToggle(
                            ctx.Children, state.Variables, "bar-notifications", "Show notifications in the bar", state.ShowOsBarNotifications,
                            Sends(new SettingsSetToggle("bar-notifications", state.ShowOsBarNotifications)))),
                    new SettingsRowModel("desktop:bar-compute", "Tokens and compute",
                        "Show today's token count and spend in the bar.",
                        Control: ctx => SettingsControls.InlineToggle(
                            ctx.Children, state.Variables, "bar-compute", "Show tokens and compute in the bar", state.ShowOsBarComputeMeter,
                            Sends(new SettingsSetToggle("bar-compute", state.ShowOsBarComputeMeter)))),
                    new SettingsRowModel("desktop:bar-clock", "Clock and schedule",
                        "Show the clock and the next schedule item in the bar.",
                        Control: ctx => SettingsControls.InlineToggle(
                            ctx.Children, state.Variables, "bar-clock", "Show clock and schedule in the bar", state.ShowOsBarClock,
                            Sends(new SettingsSetToggle("bar-clock", state.ShowOsBarClock)))),
                ]),
            ]);
    }

    private static Node Pills(string key, (string Id, string Label)[] choices, string selected, string appearanceKey) =>
        HStack(Space.Sm, [
            .. choices.Select(choice => (selected == choice.Id
                    ? PrimaryButton(choice.Label)
                    : Button(choice.Label))
                .Key($"appearance:{key}:{choice.Id}")
                .Small()
                .Style(OsMixStyles.FilterPill(selected == choice.Id))
                .Sends(new SettingsSetAppearance(appearanceKey, choice.Id))
                .ToNode())
        ]);

    private static IReadOnlyList<ComboBoxOption> ComboOptions(IReadOnlyList<SettingChoice> choices, string? current)
    {
        var options = choices.Select(static c => new ComboBoxOption(c.Id, c.Label)).ToList();
        if (!string.IsNullOrWhiteSpace(current) && !options.Any(option => string.Equals(option.Id, current, StringComparison.Ordinal)))
        {
            options.Insert(0, new ComboBoxOption(current, current));
        }

        return options;
    }
}
