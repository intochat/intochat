using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorInspector
{
    internal const string App = CreatorView.App;

    public static Node Render(
        CreatorWorkspaceState state,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        Approval[] approvals,
        CreatorView.Children? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);
        ArgumentNullException.ThrowIfNull(approvals);

        List<Node> children =
        [
            HStack(Space.Sm)[SectionHeader("Inspector"), FlexSpacer(), GhostButton("Clear selection", "x").Key("clear-selection").Small().Sends(new CreatorSelect())],
        ];
        if (controls?.TabStrip(CreatorView.InspectorTabsKey, InspectorTabsOf(state)) is { } tabs) { children.Add(tabs); }
        if (inspection.Notice is { Length: > 0 } notice) { children.Add(Banner("Note", notice)); }
        children.AddRange(SelectInspectorTab(state, inspection, timelineHops, controls));
        CreatorInspectorTabs.RenderApprovalGates(children, state, inspection, approvals);
        return VStack(Space.Sm, [.. children]);
    }

    private static IEnumerable<Node> SelectInspectorTab(
        CreatorWorkspaceState state, Inspection inspection, IReadOnlyList<TraceHop> timelineHops, CreatorView.Children? controls)
        => state.InspectorTab switch
        {
            "source" => CreatorInspectorTabs.RenderSourceTab(state, inspection),
            "signals" => CreatorInspectorTabs.RenderSignalsTab(state, inspection, timelineHops, controls),
            "state-graph" => CreatorInspectorTabs.RenderStateGraphTab(state, inspection),
            "scenarios" => CreatorInspectorTabs.RenderScenariosTab(state, inspection),
            _ => CreatorInspectorTabs.RenderStateTab(state, inspection, timelineHops),
        };

    public static TabStripProps InspectorTabsOf(CreatorWorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(
            [.. CreatorWorkspaceState.InspectorTabIds.Select(id => new TabStripItem(id, CreatorWorkspaceState.FormatInspectorTabTitle(id)))],
            AutomationName: "Inspector",
            SelectedId: state.InspectorTab);
    }

    public static QueryTableProps SignalsTableOf(CreatorWorkspaceState state, Inspection inspection, IReadOnlyList<TraceHop> timelineHops)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);
        var steps = ReplayScript.Steps(timelineHops);
        var currentSeq = Cursor(state, steps.Length) is { } at ? steps[at].Sequence : (long?)null;
        var (title, columns, rows) = BuildSignalsRows(state, inspection, timelineHops, currentSeq);
        var selected = currentSeq is { } seq && rows.Any(r => r.Id == Seq(seq)) ? Seq(seq) : null;
        return new QueryTableProps(title, columns, AutomationName: "Signals", Rows: rows, SelectedRowId: selected);
    }

    private static (string Title, QueryTableColumn[] Columns, QueryTableRow[] Rows) BuildSignalsRows(
        CreatorWorkspaceState state, Inspection inspection, IReadOnlyList<TraceHop> timelineHops, long? currentSeq)
    {
        if (inspection.Kind == Selection.Edge && inspection.Signals.Length > 0)
        {
            return (
                $"Signals · {inspection.Alias ?? inspection.Id}",
                [new("seq", "#"), new("at", "At"), new("publisher", "Publisher"), new("trace", "Trace")],
                [.. inspection.Signals.Select(s => new QueryTableRow(Seq(s.Sequence),
                    [Seq(s.Sequence), s.At.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), s.Publisher, s.TraceId ?? string.Empty]))]);
        }
        if (timelineHops.Count > 0)
        {
            var first = timelineHops.Min(h => h.At);
            return (
                $"Trace {(state.TraceId is { Length: > 0 } tid ? tid : inspection.Id)}",
                [new("seq", "#"), new("dt", "Δt"), new("publisher", "Publisher"), new("signal", "Signal"), new("cause", "Cause")],
                [.. timelineHops.Select(h => new QueryTableRow(Seq(h.Sequence),
                    [(h.Sequence == currentSeq ? "▶ " : "") + Seq(h.Sequence),
                     string.Create(CultureInfo.InvariantCulture, $"+{(h.At - first).TotalMilliseconds:0}ms"),
                     TraceFold.Indent(h.Depth) + h.Publisher, h.Alias, h.Cause ?? string.Empty]))]);
        }
        return ("Causal Signal Stream", [new("seq", "#"), new("signal", "Signal"), new("publisher", "Publisher")], []);
    }

    internal static string Seq(long sequence) => sequence.ToString(CultureInfo.InvariantCulture);

    internal static long? Cursor(CreatorWorkspaceState state, int stepCount)
        => state.ReplayCursor is { } c && stepCount > 0 ? Math.Clamp(c, 0, stepCount - 1) : null;

    internal static string[] OrderedFiles(IReadOnlyDictionary<string, string> files)
        => [.. files.Keys.Where(k => k.EndsWith(".feature", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Concat(files.Keys.Where(k => k.EndsWith(".cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            .Concat(files.Keys.Order(StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Where(files.ContainsKey)];

    internal static string? ResolveActiveFile(string? preferred, string[] orderedFiles)
        => preferred is not null && orderedFiles.Contains(preferred, StringComparer.Ordinal)
            ? preferred
            : orderedFiles.FirstOrDefault(f => f.EndsWith(".cs", StringComparison.Ordinal)) ?? orderedFiles.FirstOrDefault();

    internal static string InferLanguage(string fileName)
        => fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? "csharp"
            : fileName.EndsWith(".feature", StringComparison.OrdinalIgnoreCase) ? "gherkin"
            : fileName.EndsWith(".dart", StringComparison.OrdinalIgnoreCase) ? "dart"
            : fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "json"
            : fileName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase) ? "sql"
            : fileName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ? "yaml"
            : fileName.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ? "typescript"
            : "markdown";
}
