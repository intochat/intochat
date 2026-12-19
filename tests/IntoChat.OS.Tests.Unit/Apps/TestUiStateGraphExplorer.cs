using DigitalBrain.Rules;
using IntoChat.Aspire.Screens;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.DevUI;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit;

internal sealed class TestUiStateGraphExplorer : IStateGraphExplorer
{
    public static ServiceProvider Services()
        => new ServiceCollection().AddSingleton<IStateGraphExplorer, TestUiStateGraphExplorer>().BuildServiceProvider();

    public StateGraph? Explore(string targetTypeName, int maxStates = 32)
    {
        if (MatchesType(targetTypeName, typeof(DevUiAppState), typeof(DevUiApp))) { return UnfoldDevUi(maxStates); }
        if (MatchesType(targetTypeName, typeof(MarkdrawAppState), typeof(MarkdrawApp))) { return UnfoldMarkdraw(maxStates); }
        if (MatchesType(targetTypeName, typeof(AspireAppState), typeof(AspireApp))) { return UnfoldAspire(maxStates); }
        return null;
    }

    private static bool MatchesType(string targetName, Type stateType, Type screenType)
        => string.Equals(targetName, stateType.FullName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetName, stateType.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetName, screenType.FullName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetName, screenType.Name, StringComparison.OrdinalIgnoreCase);

    private static StateGraph UnfoldDevUi(int maxStates) => UnfoldTyped(
        nameof(DevUiAppState), typeof(DevUiAppState).FullName!, new DevUiAppState(), maxStates,
        static s => $"{s.Section}|{s.DashboardBase}|{s.GrainFilter}|{s.ReloadRevision}|{s.NavigationLocked}",
        static s => s.Status,
        static s =>
        [
            ("SelectSection(\"runtime\")", s.SelectSection("runtime")),
            ("SelectSection(\"overview\")", s.SelectSection("overview")),
            ("SelectSection(\"grains\")", s.SelectSection("grains")),
            ("SelectSection(\"silos\")", s.SelectSection("silos")),
            ("SelectSection(\"reminders\")", s.SelectSection("reminders")),
            ("SelectSection(\"invalid-tab\")", s.SelectSection("invalid-tab")),
            ("FilterByGrain(\"AgentNeuron\")", s.FilterByGrain("AgentNeuron")),
            ("FilterByGrain(\"bad/grain?filter\")", s.FilterByGrain("bad/grain?filter")),
            ("ClearGrainFilter()", s.ClearGrainFilter()),
            ("Reload()", s.Reload()),
        ],
        static s => s.ValidDashboardBaseInvariant && s.ValidSectionInvariant && s.ValidGrainFilterInvariant && s.BoundedReloadInvariant && s.ValidTransitionInvariant);

    private static StateGraph UnfoldMarkdraw(int maxStates) => UnfoldTyped(
        nameof(MarkdrawAppState), typeof(MarkdrawAppState).FullName!, new MarkdrawAppState(), maxStates,
        static s => $"{s.ActiveDocument}|{s.ActiveTool}|{s.ZoomPercent}|{s.ActiveLayer}|{s.Revision}",
        static s => $"{s.ActiveTool} {s.ZoomPercent}% L{s.ActiveLayer}",
        static s =>
        [
            ("SelectTool(\"select\")", s.SelectTool("select")),
            ("SelectTool(\"rect\")", s.SelectTool("rect")),
            ("SelectTool(\"diamond\")", s.SelectTool("diamond")),
            ("SelectTool(\"arrow\")", s.SelectTool("arrow")),
            ("SelectTool(\"laser-invalid\")", s.SelectTool("laser-invalid")),
            ("SetZoom(100)", s.SetZoom(100)),
            ("SetZoom(150)", s.SetZoom(150)),
            ("SetZoom(10)", s.SetZoom(10)),
            ("SelectLayer(1)", s.SelectLayer(1)),
            ("SelectLayer(2)", s.SelectLayer(2)),
            ("SelectLayer(0)", s.SelectLayer(0)),
            ("SwitchTemplate(\"pipeline\")", s.SwitchTemplate("pipeline")),
            ("SwitchTemplate(\"unknown\")", s.SwitchTemplate("unknown")),
        ],
        static s => s.PositiveRevision && s.ValidSceneFormat && s.NonNullScene && s.ValidActiveTool && s.ValidZoomBounds && s.ValidLayerBounds && s.ValidViewLens);

    private static StateGraph UnfoldAspire(int maxStates) => UnfoldTyped(
        nameof(AspireAppState), typeof(AspireAppState).FullName!, new AspireAppState(), maxStates,
        static s => $"{s.Section}|{s.BaseUrl}|{s.TraceId}|{s.ReloadRevision}|{s.IsConfiguredEndpoint}",
        static s => s.Status,
        static s =>
        [
            ("SelectSection(\"resources\")", s.SelectSection("resources")),
            ("SelectSection(\"traces\")", s.SelectSection("traces")),
            ("SelectSection(\"structuredlogs\")", s.SelectSection("structuredlogs")),
            ("SelectSection(\"consolelogs\")", s.SelectSection("consolelogs")),
            ("SelectSection(\"metrics\")", s.SelectSection("metrics")),
            ("SelectSection(\"invalid-section\")", s.SelectSection("invalid-section")),
            ("FocusTrace(\"4bf92f3577b34da6a3ce929d0e0e4736\")", s.FocusTrace("4bf92f3577b34da6a3ce929d0e0e4736")),
            ("FocusTrace(\"bad/trace?id\")", s.FocusTrace("bad/trace?id")),
            ("ConnectEndpoint(\"http://localhost:18888\")", s.ConnectEndpoint("http://localhost:18888")),
            ("ConnectEndpoint(\"ftp://invalid.example\")", s.ConnectEndpoint("ftp://invalid.example")),
            ("Reload()", s.Reload()),
        ],
        static s => s.ValidBaseUrlInvariant && s.ValidSectionInvariant && s.ValidTraceDeepLinkInvariant && s.BoundedReloadInvariant && s.ValidTransitionInvariant);

    private static StateGraph UnfoldTyped<TState>(
        string name, string typeName, TState initial, int maxStates,
        Func<TState, string> fingerprint, Func<TState, string> label,
        Func<TState, IEnumerable<(string Command, Decision<TState> Outcome)>> commands,
        Func<TState, bool> checkInvariants) where TState : class
    {
        var states = new List<StateGraphNode>();
        var stateIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var transitions = new List<StateGraphTransition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var violations = new List<ExplorerViolation>();
        var queue = new Queue<(StateGraphNode Node, TState State)>();
        var truncated = false;
        var s0 = new StateGraphNode("s0", 0, 0, label(initial), fingerprint(initial));
        states.Add(s0);
        stateIds[s0.Fingerprint] = s0.Id;
        queue.Enqueue((s0, initial));

        while (queue.Count > 0)
        {
            var (curNode, curState) = queue.Dequeue();
            if (!checkInvariants(curState)) { violations.Add(new ExplorerViolation(curNode.Id, curNode.Label, "Invariant", name, $"Invariant check failed for {name}.")); }
            foreach (var (cmd, outcome) in commands(curState))
            {
                if (outcome.IsRefused)
                {
                    if (seen.Add($"{curNode.Id}|{cmd}|refused")) { transitions.Add(new StateGraphTransition(curNode.Id, curNode.Id, cmd, false, [], outcome.Rejection.Rules, outcome.Rejection.Messages)); }
                    continue;
                }
                var next = outcome.Next!;
                var fp = fingerprint(next);
                if (!stateIds.TryGetValue(fp, out var targetId))
                {
                    if (states.Count >= maxStates) { truncated = true; continue; }
                    targetId = $"s{states.Count}";
                    var nextNode = new StateGraphNode(targetId, states.Count, curNode.Depth + 1, label(next), fp);
                    states.Add(nextNode);
                    stateIds[fp] = targetId;
                    queue.Enqueue((nextNode, next));
                }
                if (seen.Add($"{curNode.Id}|{cmd}|{targetId}")) { transitions.Add(new StateGraphTransition(curNode.Id, targetId, cmd, true, [], [], [])); }
            }
        }
        return new StateGraph(name, typeName, states, transitions, violations, truncated);
    }
}
