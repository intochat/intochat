using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

public sealed partial class GalleryApp
{
    protected override Node Render(GalleryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var ui = this.Controls();
        var page = GalleryPages.Find(state.Page) ?? GalleryPages.All[0];
        var sidebar = BuildSidebar(ui, state, page);
        var densityToolbar = BuildDensityToolbar(ui, state.Density);
        var body = BuildBody(ui, state, page);
        return AppShell(key: "gallery-shell", toolbar: densityToolbar, sidebar: sidebar, body: body, paneToggles: false);
    }

    private Node BuildSidebar(ScreenControlKit ui, GalleryState state, GalleryPage page)
    {
        var query = state.SearchQuery.Trim();
        var browsable = GalleryPages.All.Where(p => !GalleryDocCatalog.IsInternalControlWireView(p.Id) || p.Id == page.Id).ToArray();
        var visible = string.IsNullOrEmpty(query) ? browsable : browsable.Where(p => MatchesQuery(p, page.Id, query)).ToArray();
        if (visible.Length == 0)
        {
            visible = browsable;
        }

        return VStack(Space.Sm)[
            ui.SearchBox("nav-filter", "Filter controls & patterns…", value: state.SearchQuery, automationName: "Filter gallery pages", onSearch: Sends(new GalleryFilter())),
            Child<IListBoxControl, ListBoxProps>(
                GalleryPages.Nav,
                new ListBoxProps(
                    [.. visible.Select(item => new ListBoxItem(item.Id, GalleryDocCatalog.DisplayTitleOf(item), Group: item.Group, Icon: GalleryDocCatalog.IconOf(item)))],
                    AutomationName: "Gallery pages",
                    SelectedId: page.Id))
        ];
    }

    private static bool MatchesQuery(GalleryPage p, string activeId, string query)
        => GalleryDocCatalog.DisplayTitleOf(p).Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Group.Contains(query, StringComparison.OrdinalIgnoreCase)
            || GalleryDocCatalog.NavGroupOf(p).Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Id == activeId;

    private Node BuildDensityToolbar(ScreenControlKit ui, string rawDensity)
    {
        var active = NormalizeDensity(rawDensity);
        (string Id, string Label, string Meta)[] choices = [("compact", "Compact", "28px"), ("comfortable", "Comfortable", "32px"), ("spacious", "Spacious", "36px")];
        var summary = $"Row {(active == "compact" ? "28" : active == "spacious" ? "36" : "32")}px · Card {(active == "compact" ? "14" : active == "spacious" ? "22" : "18")}px";
        var buttons = choices.Select(c => ui.Button(
            $"gallery-density-{c.Id}", $"{c.Label} · {c.Meta}", compact: true,
            variant: active == c.Id ? ButtonVariant.Soft : ButtonVariant.Ghost, size: ControlSize.Sm, onClick: Sends(new GallerySetDensity(c.Id)))).ToArray();
        return HStack(Space.Sm, [MutedText("OS Density").ToNode(), OverflowSafeActionRow(buttons, maxVisible: 3, automationName: "OS density selector"), FlexSpacer(), new Badge(summary)]).ToNode();
    }

    private Node BuildBody(ScreenControlKit ui, GalleryState state, GalleryPage page)
    {
        var figCraftAction = GhostButton("Open in FigCraft", "pen-tool").Key("open-figcraft-kit").Small().Shortcut("⌘O")
            .Tooltip($"Open {GalleryDocCatalog.FigCraftWorkspacePath} in FigCraft Studio")
            .WithIntent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft").ToNode();
        var badge = new TagPill(GalleryDocCatalog.NavGroupOf(page), page.Group == GalleryPages.ControlNeuron ? "accent" : "neutral", GalleryDocCatalog.IconOf(page));
        Node clearNode = state.Log.Length > 0
            ? ui.Button("clear-log", "Clear", icon: "trash-2", tone: "ghost", compact: true, onClick: Sends(new GalleryClearLog()))
            : new TagPill("0 events", "neutral");
        var sections = new List<Node>
        {
            SettingsSection($"preview:{page.Id}", page.Group == GalleryPages.ControlNeuron ? "INTERACTIVE CONTROL NEURON" : "LIVE PREVIEW STAGE", [Card("", "", [.. RenderPage(page, state)]).ToNode()], trailing: badge, flat: true),
            SettingsSection($"sdk:{page.Id}", "C# INTOCHAT.OS.UI.KIT SDK", [GalleryDocCatalog.RenderCodeCard(GalleryDocSnippets.CSharpSnippetOf(page))], flat: true),
            SettingsSection("event-log", "Published Neuron Signals", [Card("", "", [.. EventLog(state)]).ToNode()], trailing: clearNode, flat: true),
        };
        var title = page.Group == GalleryPages.DataNode ? $"{GalleryDocCatalog.DisplayTitleOf(page)} ({page.Id})" : GalleryDocCatalog.DisplayTitleOf(page);
        return SettingsPage(key: $"gallery-page:{page.Id}", title: title, line: GalleryDocCatalog.SubtitleOf(page), trailing: figCraftAction, sections: sections);
    }

    private IEnumerable<Node> RenderPage(GalleryPage page, GalleryState state)
    {
        if (page.Group == GalleryPages.DataNode)
        {
            if (GalleryDocCatalog.IsInternalControlWireView(page.Id))
            {
                var hostControl = page.Id.EndsWith("ControlView", StringComparison.Ordinal) ? "control." + page.Id[..^"ControlView".Length] : page.Id[..^"View".Length];
                return [Banner($"Internal Wire View (`{page.Id}`)", $"Rendered automatically by its stateful `{hostControl}` ControlNeuron slot; inspect `{hostControl}` under Controls for live interaction.", "neutral")];
            }

            var examples = GalleryPages.Examples(page.Id);
            return examples.Count > 0 ? examples : GalleryDocFallbackB.PreviewOf(page.Id);
        }

        return GalleryControlPages.RenderControlPage(this, this.Controls(), page, state, _brain);
    }

    internal Node ChildControl<TControl, TProps>(string key, TProps props)
        where TControl : class, IControl<TProps>
        where TProps : ControlProps
        => Child<TControl, TProps>(key, props);

    internal Command SendSignal<TSignal>(TSignal signal) where TSignal : Signal => Sends(signal);

    private static IEnumerable<Node> EventLog(GalleryState state)
        => state.Log.Length == 0
            ? [MutedText("No signals published yet — interact with the control above to inspect live Neuron telemetry.").ToNode()]
            : state.Log.Reverse().Select(entry => HStack(Space.Sm)[
                new Badge(entry.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
                new Badge(entry.Control, "accent"),
                Text(entry.Signal),
                MutedText(entry.ArgsJson)
            ].ToNode());
}
