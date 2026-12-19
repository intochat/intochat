using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

internal static class SettingsShell
{
    public static Node Render(SettingsAppState state, Node activeSubScreen, Rejected? lastRejection, SettingsChildren children)
    {
        var section = SettingsAppState.NormalizeSection(state.Section);
        Node?[] contentChildren =
        [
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
        ];

        return AppShell(
            key: "settings-shell",
            sidebar: BuildSidebar(state, section),
            body: VStack(Space.Md, contentChildren),
            toolbar: null,
            transition: state.ActiveTransition,
            sidebarResizable: false,
            paneToggles: false);
    }

    private static Node BuildSidebar(SettingsAppState state, string activeSection)
    {
        var filtered = SettingsAppState.FilterSections(state.SearchQuery);
        var nodes = new List<Node?>
        {
            SearchField("Search settings").Key(SettingsControls.Search).NoLabel().Value(state.SearchQuery).SendsOnChange(Sends(new SettingsFilter())).ToNode(),
        };

        if (filtered.Count == 0)
        {
            nodes.Add(Empty("No matching sections", $"Nothing matched '{state.SearchQuery}'.",
                PrimaryButton("Show all sections").Key("settings:empty-reset").Sends(new SettingsClearSearch())));
            return VStack(Space.Sm, nodes.ToArray());
        }

        nodes.AddRange(filtered.Where(static e => e.SectionId != "danger").Select(entry =>
            (Node?)NavItem($"nav-{entry.SectionId}", entry.Title, entry.Icon, $"navigate:{entry.SectionId}",
                selected: activeSection == entry.SectionId, command: Sends(new SettingsNavigate(entry.SectionId)))));

        if (filtered.FirstOrDefault(static e => e.SectionId == "danger") is { } danger)
        {
            nodes.Add(Divider());
            nodes.Add(NavItem("nav-danger", danger.Title, danger.Icon, "navigate:danger",
                selected: activeSection == "danger", command: Sends(new SettingsNavigate("danger"))));
        }

        return VStack(Space.Sm, nodes.ToArray());
    }

    private static Node RenderModalSheet(SettingsAppState state, string sheet, Func<string, FormProps, Node>? form)
    {
        var spec = ModalSheetSpec.Resolve(sheet);
        var extraActions = spec.ExtraActions?.Invoke();
        var dismiss = GhostButton("Dismiss", "x").Key("settings:close-sheet").Small().Sends(new SettingsNavigate(state.Section, state.SubPage, "")).ToNode();
        Node[] actions = extraActions is { Length: > 0 } ? [.. extraActions, dismiss] : [dismiss];
        return Sheet(spec.Title, spec.Detail)[
            VStack(Space.Sm, form?.Invoke(SettingsControls.SheetFormKey(sheet), spec.ToFormProps()),
                OverflowSafeActionRow(actions, maxVisible: 3, automationName: $"{spec.Title} actions"))
        ];
    }
}
