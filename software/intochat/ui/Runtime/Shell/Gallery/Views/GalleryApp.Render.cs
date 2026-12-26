using System.Globalization;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Gallery;

internal sealed partial class GalleryApp
{
    protected override Node RenderNode(GalleryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var page = GalleryPages.Find(state.Page) ?? GalleryPages.All[0];
        var sidebar = BuildSidebar(state, page);
        var densityToolbar = BuildDensityToolbar(state.Density);
        var body = BuildBody(state, page);
        return new AppShellNode("gallery-shell", sidebar, body, densityToolbar, PaneToggles: false);
    }

    private static Node BuildSidebar(GalleryState state, GalleryPage page)
    {
        var query = state.SearchQuery.Trim();
        var browsable = GalleryPages.All.Where(p => !GalleryDocCatalog.IsInternalControlWireView(p.Id) || p.Id == page.Id).ToArray();
        var visible = string.IsNullOrEmpty(query) ? browsable : browsable.Where(p => MatchesQuery(p, page.Id, query)).ToArray();
        if (visible.Length == 0)
        {
            visible = browsable;
        }

        return VStack(Space.Sm, [
            (Field("Filter", FieldKind.Search, "Filter controls & patterns…", "nav-filter") with { Value = state.SearchQuery }).SendsOnChange(new GalleryFilter()),
            .. visible.Select(item => (Node)new NavItemNode(
                $"nav:{item.Id}",
                GalleryDocCatalog.DisplayTitleOf(item),
                GalleryDocCatalog.IconOf(item),
                item.Id,
                Selected: item.Id == page.Id,
                Command: Sends(new GalleryOpen(item.Id))))
        ]);
    }

    private static bool MatchesQuery(GalleryPage p, string activeId, string query)
        => GalleryDocCatalog.DisplayTitleOf(p).Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Group.Contains(query, StringComparison.OrdinalIgnoreCase)
            || GalleryDocCatalog.NavGroupOf(p).Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Id == activeId;

    private static Node BuildDensityToolbar(string rawDensity)
    {
        var active = NormalizeDensity(rawDensity);
        (string Id, string Label, string Meta)[] choices = [("compact", "Compact", "28px"), ("comfortable", "Comfortable", "32px"), ("spacious", "Spacious", "36px")];
        var summary = $"Row {(active == "compact" ? "28" : active == "spacious" ? "36" : "32")}px · Card {(active == "compact" ? "14" : active == "spacious" ? "22" : "18")}px";
        var buttons = choices.Select(c => (Node)Kit.Button(
            $"{c.Label} · {c.Meta}",
            new GallerySetDensity(c.Id),
            active == c.Id ? ButtonVariant.Soft : ButtonVariant.Ghost,
            key: $"gallery-density-{c.Id}",
            small: true)).ToArray();
        return HStack(Space.Sm, new Text("OS Density") { Tone = "muted" }, new ActionRowNode(buttons, MaxVisible: 3, AutomationName: "OS density selector"), new Spacer(0), new Badge(summary));
    }

    private static Node BuildBody(GalleryState state, GalleryPage page)
    {
        var figCraftAction = Kit.Button("Open in FigCraft", new Intent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft"), ButtonVariant.Ghost, "pen-tool", "open-figcraft-kit", small: true)
            .Shortcut("⌘O") with { Tooltip = $"Open {GalleryDocCatalog.FigCraftWorkspacePath} in FigCraft Studio" };
        var badge = new TagPill(GalleryDocCatalog.NavGroupOf(page), page.Group == GalleryPages.ControlNeuron ? "accent" : "neutral", GalleryDocCatalog.IconOf(page));
        Node clearNode = state.Log.Length > 0
            ? Kit.Button("Clear", new GalleryClearLog(), ButtonVariant.Ghost, icon: "trash-2", key: "clear-log", small: true)
            : new TagPill("0 events", "neutral");
        var sections = new List<Node>
        {
            new SettingsSectionNode($"preview:{page.Id}", page.Group == GalleryPages.ControlNeuron ? "INTERACTIVE CONTROL NEURON" : "LIVE PREVIEW STAGE", [new Card("", "", [.. RenderPage(page, state)])], badge, Flat: true),
            new SettingsSectionNode($"sdk:{page.Id}", "C# INTOCHAT.OS.UI.KIT SDK", [GalleryDocCatalog.RenderCodeCard(GalleryDocSnippets.CSharpSnippetOf(page))], Flat: true),
            new SettingsSectionNode("event-log", "Published Neuron Signals", [new Card("", "", [.. EventLog(state)])], clearNode, Flat: true),
        };
        var title = page.Group == GalleryPages.DataNode ? $"{GalleryDocCatalog.DisplayTitleOf(page)} ({page.Id})" : GalleryDocCatalog.DisplayTitleOf(page);
        return new SettingsPageNode($"gallery-page:{page.Id}", title, sections, Line: GalleryDocCatalog.SubtitleOf(page), Trailing: figCraftAction);
    }

    private static IEnumerable<Node> RenderPage(GalleryPage page, GalleryState state)
    {
        if (page.Group == GalleryPages.DataNode)
        {
            if (GalleryDocCatalog.IsInternalControlWireView(page.Id))
            {
                var hostControl = page.Id.EndsWith("ControlView", StringComparison.Ordinal) ? "control." + page.Id[..^"ControlView".Length] : page.Id[..^"View".Length];
                return [new InfoBar($"Internal Wire View (`{page.Id}`)", $"Rendered automatically by its stateful `{hostControl}` ControlNeuron slot; inspect `{hostControl}` under Controls for live interaction.", "neutral")];
            }

            var examples = GalleryPages.Examples(page.Id);
            return examples.Count > 0 ? examples : GalleryDocFallbackB.PreviewOf(page.Id);
        }

        return GalleryControlPages.RenderControlPage(page, state);
    }

    internal Command SendSignal<TSignal>(TSignal signal) where TSignal : Signal => Sends(signal);

    private static IEnumerable<Node> EventLog(GalleryState state)
        => state.Log.Length == 0
            ? [new Text("No signals published yet — interact with the control above to inspect live Neuron telemetry.") { Tone = "muted" }]
            : state.Log.Reverse().Select(entry => HStack(
                Space.Sm,
                new Badge(entry.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
                new Badge(entry.Control, "accent"),
                new Text(entry.Signal),
                new Text(entry.ArgsJson) { Tone = "muted" }));
}