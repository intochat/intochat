using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Creator;

internal static class CreatorGraphExplorer
{
    public static StateGraph BuildCreatorGraph()
    {
        var initial = new CreatorWorkspaceState();
        var states = new List<StateGraphNode>();
        var stateIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var transitions = new List<StateGraphTransition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var violations = new List<ExplorerViolation>();
        var queue = new Queue<(StateGraphNode Node, CreatorWorkspaceState State)>();
        var s0 = new StateGraphNode("s0", 0, 0, $"{initial.CanvasMode}/{initial.InspectorTab}", FingerprintState(initial));
        states.Add(s0);
        stateIds[s0.Fingerprint] = s0.Id;
        queue.Enqueue((s0, initial));

        while (queue.Count > 0)
        {
            var (curNode, curState) = queue.Dequeue();
            if (!curState.ValidReplayCursor || !curState.ValidInspectorTab || !curState.ValidCanvasMode || !curState.ConsistentStateGraphFlag)
            {
                violations.Add(new ExplorerViolation(curNode.Id, curNode.Label, "Invariant", nameof(CreatorWorkspaceState), "Creator state invariant violated."));
            }
            ExploreTransitions(curNode, curState, states, stateIds, transitions, seen, queue);
        }
        return new StateGraph(nameof(CreatorWorkspaceState), typeof(CreatorWorkspaceState).FullName!, states, transitions, violations, false);
    }

    private static void ExploreTransitions(
        StateGraphNode curNode, CreatorWorkspaceState curState, List<StateGraphNode> states, Dictionary<string, string> stateIds,
        List<StateGraphTransition> transitions, HashSet<string> seen, Queue<(StateGraphNode, CreatorWorkspaceState)> queue)
    {
        (string Cmd, Decision<CreatorWorkspaceState> Outcome)[] steps =
        [
            ("ToggleStateGraph()", curState.ToggleStateGraph()),
            ("SelectInspectorTab(\"state\")", curState.SelectInspectorTab("state")),
            ("SelectInspectorTab(\"source\")", curState.SelectInspectorTab("source")),
            ("SelectInspectorTab(\"signals\")", curState.SelectInspectorTab("signals")),
            ("SelectInspectorTab(\"state-graph\")", curState.SelectInspectorTab("state-graph")),
            ("SelectInspectorTab(\"scenarios\")", curState.SelectInspectorTab("scenarios")),
            ("SelectInspectorTab(\"invalid\")", curState.SelectInspectorTab("invalid")),
            ("SwitchCanvasMode(\"skills\")", curState.SwitchCanvasMode("skills")),
            ("SwitchCanvasMode(\"brain\")", curState.SwitchCanvasMode("brain")),
            ("SwitchCanvasMode(\"state\")", curState.SwitchCanvasMode("state")),
            ("SwitchCanvasMode(\"live\")", curState.SwitchCanvasMode("live")),
            ("SwitchCanvasMode(\"invalid\")", curState.SwitchCanvasMode("invalid")),
            ("StepTimeline(\"next\", 0)", curState.StepTimeline("next", 0)),
            ("StepTimeline(\"next\", 4)", curState.StepTimeline("next", 4)),
        ];
        foreach (var (cmd, outcome) in steps)
        {
            RecordStep(curNode, cmd, outcome, states, stateIds, transitions, seen, queue);
        }
    }

    private static void RecordStep(
        StateGraphNode curNode, string cmd, Decision<CreatorWorkspaceState> outcome, List<StateGraphNode> states,
        Dictionary<string, string> stateIds, List<StateGraphTransition> transitions, HashSet<string> seen, Queue<(StateGraphNode, CreatorWorkspaceState)> queue)
    {
        if (outcome.IsRefused)
        {
            if (seen.Add($"{curNode.Id}|{cmd}|refused"))
            {
                transitions.Add(new StateGraphTransition(curNode.Id, curNode.Id, cmd, false, [], outcome.Rejection.Rules, outcome.Rejection.Messages));
            }
            return;
        }
        var next = outcome.Next!;
        var fp = FingerprintState(next);
        if (!stateIds.TryGetValue(fp, out var targetId))
        {
            if (states.Count >= 24) { return; }
            targetId = $"s{states.Count}";
            var nextNode = new StateGraphNode(targetId, states.Count, curNode.Depth + 1, $"{next.CanvasMode}/{next.InspectorTab}", fp);
            states.Add(nextNode);
            stateIds[fp] = targetId;
            queue.Enqueue((nextNode, next));
        }
        if (seen.Add($"{curNode.Id}|{cmd}|{targetId}"))
        {
            transitions.Add(new StateGraphTransition(curNode.Id, targetId, cmd, true, [], [], []));
        }
    }

    private static string FingerprintState(CreatorWorkspaceState s)
        => $"{s.InspectorTab}|{s.CanvasMode}|{s.ShowStateGraph}|{s.ReplayCursor}|{s.ReplayStepCount}|{s.SkillTab}";
}
