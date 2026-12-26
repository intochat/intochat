using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Rendering;

internal static class SettingsShell
{
    public static Node Render(SettingsAppState state, Node activeSubScreen, Rejected? lastRejection, SettingsChildren children)
    {
        var section = SettingsAppState.NormalizeSection(state.Section);
        Node?[] contentChildren =
        [
            lastRejection is not null
                ? new ErrorBoundaryNode(
                    "Could not apply setting",
                    string.Join(" ", lastRejection.Messages),
                    $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                    AutomationName: "Settings validation error")
                : null,
            !string.IsNullOrEmpty(state.Sheet)
                ? RenderModalSheet(state, state.Sheet!, children.Form)
                : null,
            activeSubScreen,
        ];

        return new AppShellNode(
            "settings-shell",
            BuildSidebar(state, section),
            VStack(Space.Md, contentChildren),
            Toolbar: null,
            SidebarResizable: false,
            PaneToggles: false);
    }

    private static Node BuildSidebar(SettingsAppState state, string activeSection)
    {
        var filtered = SettingsAppState.FilterSections(state.SearchQuery);
        var nodes = new List<Node?>
        {
            (Field("Search", FieldKind.Search, "Search settings", SettingsControls.Search) with { Value = state.SearchQuery }).SendsOnChange(new SettingsFilter()),
        };

        if (filtered.Count == 0)
        {
            nodes.Add(new EmptyStateNode("No matching sections", $"Nothing matched '{state.SearchQuery}'.",
                [Kit.Button("Show all sections", new SettingsClearSearch(), ButtonVariant.Primary, key: "settings:empty-reset")]));
            return VStack(Space.Sm, nodes.ToArray());
        }

        nodes.AddRange(filtered.Where(static e => e.SectionId != "danger").Select(entry =>
            (Node?)new NavItemNode($"nav-{entry.SectionId}", entry.Title, entry.Icon, $"navigate:{entry.SectionId}",
                Selected: activeSection == entry.SectionId, Command: Sends(new SettingsNavigate(entry.SectionId)))));

        if (filtered.FirstOrDefault(static e => e.SectionId == "danger") is { } danger)
        {
            nodes.Add(new Divider());
            nodes.Add(new NavItemNode("nav-danger", danger.Title, danger.Icon, "navigate:danger",
                Selected: activeSection == "danger", Command: Sends(new SettingsNavigate("danger"))));
        }

        return VStack(Space.Sm, nodes.ToArray());
    }

    private static Node RenderModalSheet(SettingsAppState state, string sheet, Func<string, FormInput[], string, string, Command?, bool, Node>? form)
    {
        var spec = ModalSheetSpec.Resolve(sheet);
        var extraActions = spec.ExtraActions?.Invoke();
        var dismiss = Kit.Button("Dismiss", new SettingsNavigate(state.Section, state.SubPage, ""), ButtonVariant.Ghost, "x", "settings:close-sheet", small: true);
        Node[] actions = extraActions is { Length: > 0 } ? [.. extraActions, dismiss] : [dismiss];
        return new Card(spec.Title, spec.Detail,
        [
            VStack(
                Space.Sm,
                spec.BuildForm(SettingsControls.SheetFormKey(sheet), form),
                new ActionRowNode(actions, MaxVisible: 3, AutomationName: $"{spec.Title} actions"))
        ]);
    }
}
