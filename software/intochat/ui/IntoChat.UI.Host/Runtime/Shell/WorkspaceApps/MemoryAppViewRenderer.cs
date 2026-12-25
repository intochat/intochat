using System.Globalization;
using IntoChat.UI;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.WorkspaceApps;

internal static class MemoryAppViewRenderer
{
    private const string LayerHealthStripText = "Layers: FastCDC CAS · RelateDB Zettelkasten · Qdrant 384-D · Graph B CSR";
    private static readonly string[] Scopes = ["owner", "workspace", "squad"];

    public static Node Render(MemoryAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var rows = state.Items
            .Select(static i => (IReadOnlyList<string>)[i.Kind, i.Title, i.Snippet, i.Score.ToString("0.00", CultureInfo.InvariantCulture)])
            .ToArray();

        return VStack(
            Space.Md,
            RenderHeader(state),
            RenderLayerHealthStrip(),
            RenderMetrics(state),
            RenderToolbar(state),
            new DataTable("Indexed Memories", ["Kind", "Subject", "Snippet", "Score"], rows, From: "Memory"));
    }

    private static Row RenderHeader(MemoryAppState state) => HStack(
        Space.Sm,
        new Heading("Memory", 2, state.Status),
        new Spacer(0),
        Button("Refresh", new MemoryRefreshSignal(state.ActiveScope, state.Query), ButtonVariant.Primary, Icons.RefreshCw, "memory-refresh", small: true));

    private static Text RenderLayerHealthStrip() => new(LayerHealthStripText);

    private static Grid RenderMetrics(MemoryAppState state) => Grid(
        4,
        Space.Sm,
        new MetricTileNode("kpi-memory-indexed", "memory", "Memories Indexed", state.Items.Length.ToString(CultureInfo.InvariantCulture), Delta: state.ActiveScope, DeltaTone: "accent"),
        new MetricTileNode("kpi-memory-s1", "memory", "System-1 Reflex Hits", state.System1Hits.ToString(CultureInfo.InvariantCulture), Delta: "0-token fast path", DeltaTone: "done"),
        new MetricTileNode("kpi-memory-rules", "memory", "Promoted Rules", state.PromotedRules.ToString(CultureInfo.InvariantCulture), Delta: "Verified", DeltaTone: "done"),
        new MetricTileNode("kpi-memory-knots", "memory", "Graph B Knots", state.GraphBKnots.ToString(CultureInfo.InvariantCulture), Delta: "Resonance field", DeltaTone: "neutral"));

    private static Row RenderToolbar(MemoryAppState state) => HStack(
        Space.Sm,
        (Field("Search", FieldKind.Search, "Search memories, rules, or Graph B knots…", "memory-search") with { Value = state.Query })
            .SendsOnChange(new MemorySearchSignal()),
        RenderScopeSelector(state));

    private static ActionRowNode RenderScopeSelector(MemoryAppState state) => new(
        [
            .. Scopes.Select(s => Button(
                s,
                new MemoryRefreshSignal(s, state.Query),
                string.Equals(s, state.ActiveScope, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Ghost,
                key: $"memory-scope-{s}",
                small: true))
        ],
        MaxVisible: 3,
        AutomationName: "Memory scope selector");
}
