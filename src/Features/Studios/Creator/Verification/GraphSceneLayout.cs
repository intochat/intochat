using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents.Context;

namespace IntoChat.OS.Apps.Creator;

internal static class GraphSceneLayout
{
    public static BrainSceneNode BuildUnitStateScene(
        string alias,
        UnitStateSpaceSummary summary,
        int passPct,
        CreatorSynapseDefinition? synapse)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        var coreStatus = clampedPct == 0 ? "error" : (clampedPct >= 100 ? "done" : "working");
        var stateLabel = summary.StateType ?? synapse?.Name ?? alias;
        var stateNodeId = $"state:{stateLabel}";
        var nodes = new List<BrainGraphNode>();
        var synapses = new List<BrainGraphSynapse>();

        PlaceTriggerColumn(alias, summary.Triggers, stateNodeId, clampedPct, nodes, synapses);
        nodes.Add(CreateHubNode(stateNodeId, stateLabel, alias, summary.Commands.Count + summary.Capabilities.Count, coreStatus, clampedPct));

        var operations = summary.Commands
            .Concat(summary.Capabilities.Where(cap => !summary.Commands.Any(c => c.Contains(cap, StringComparison.Ordinal))))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        PlaceOutcomeColumn(alias, stateNodeId, operations, summary.Candidates, summary.Events, coreStatus, clampedPct, nodes, synapses);

        foreach (var rule in summary.Rules)
        {
            synapses.Add(new BrainGraphSynapse(stateNodeId, stateNodeId, $"Guard [refused: {rule}]", Active: false));
        }

        return new BrainSceneNode(nodes, synapses, stateNodeId) { PauseRotation = true };
    }

    public static BrainSceneNode BuildIntrospectedGraphScene(UiStateGraphSnapshot snapshot, int passPct = 100)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var clampedPct = Math.Clamp(passPct, 0, 100);
        var nodes = PlaceLayeredStates(snapshot, clampedPct);
        var synapses = snapshot.Transitions.Select(edge =>
        {
            var label = edge.Accepted
                ? (edge.Signals.Length > 0 ? $"{edge.Command} -> {string.Join(", ", edge.Signals)}" : edge.Command)
                : $"{edge.Command} [refused: {(edge.BrokenRules.Length > 0 ? string.Join(", ", edge.BrokenRules) : "guard_rule")}]";
            return new BrainGraphSynapse(edge.FromId, edge.ToId, label, Active: edge.Accepted);
        }).ToList();
        return new BrainSceneNode(nodes, synapses, snapshot.States.FirstOrDefault()?.Id) { PauseRotation = true };
    }

    public static BrainSceneNode BuildWorkflowOrFlowScene(string name, CreatorSynapseDefinition? definition, int passPct)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        string[] steps = ["trigger", "execute", "approval-gate", "complete"];
        var isDone = definition?.Runs > 0 && string.Equals(definition.LastRun, "Succeeded", StringComparison.OrdinalIgnoreCase);
        var status = isDone ? "done · 100%" : string.Create(CultureInfo.InvariantCulture, $"idle · {clampedPct}%");
        var nodes = new List<BrainGraphNode>(steps.Length);
        var synapses = new List<BrainGraphSynapse>();

        for (var i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            var stepId = $"step:{i}:{step}";
            var x = (i - ((steps.Length - 1) / 2.0)) * 220.0;
            var kind = i == 0 ? "initial" : (step.Contains("verify", StringComparison.OrdinalIgnoreCase) ? "verify" : "slice");
            nodes.Add(new BrainGraphNode(stepId, step, $"flow://{name}/{step}", kind, x, 0, 0, status, $"{definition?.Form.ToString() ?? "Workflow"} · {name}"));
            if (i > 0)
            {
                var active = isDone || i == 1;
                synapses.Add(new BrainGraphSynapse($"step:{i - 1}:{steps[i - 1]}", stepId, active ? $"advance:{step}" : $"candidate:{step}", Active: active));
            }
            if (step.Contains("approv", StringComparison.OrdinalIgnoreCase))
            {
                synapses.Add(new BrainGraphSynapse(stepId, stepId, $"{step} [refused: person_confirmation_required]", Active: false));
            }
        }
        return new BrainSceneNode(nodes, synapses, nodes[0].Id) { PauseRotation = true };
    }

    public static BrainSceneNode BuildCatalogSynapseScene(CreatorSynapseDefinition synapse, int passPct)
    {
        var clampedPct = Math.Clamp(passPct, 0, 100);
        var triggerId = $"trigger:{synapse.Id}";
        var hubId = $"synapse-hub:{synapse.Id}";
        var actionId = $"action:{synapse.Id}";
        var candidateId = $"candidate:{synapse.Id}";
        var subtitle = string.IsNullOrWhiteSpace(synapse.Description)
            ? string.Create(CultureInfo.InvariantCulture, $"{synapse.Form} · {synapse.Runs} run(s)")
            : synapse.Description;
        var nodes = new List<BrainGraphNode>
        {
            new(triggerId, synapse.Form == CreatorSynapseForm.App ? "Command / Tick" : "Signal Trigger", $"signal://{synapse.Name}/trigger", "unit", -240, 0, 0, string.Create(CultureInfo.InvariantCulture, $"active · {clampedPct}%"), $"{synapse.Form} Ingress"),
            new(hubId, synapse.Name, $"synapse://{synapse.Id}", synapse.Form == CreatorSynapseForm.App ? "app" : "initial", 0, 0, 0, string.Create(CultureInfo.InvariantCulture, $"{(clampedPct == 0 ? "error" : "done")} · {clampedPct}%"), subtitle),
            new(actionId, synapse.Form == CreatorSynapseForm.App ? "Publish View & State" : "Commit Reaction", $"synapse://{synapse.Id}/commit", "verify", 240, -56, 0, string.Create(CultureInfo.InvariantCulture, $"done · {clampedPct}%"), synapse.LastRun ?? "Accepted path"),
            new(candidateId, "Draft / Dry-Run", $"synapse://{synapse.Id}/draft", "worktree", 240, 56, 0, string.Create(CultureInfo.InvariantCulture, $"standby · {clampedPct}%"), "Candidate preview"),
        };
        var synapses = new List<BrainGraphSynapse>
        {
            new(triggerId, hubId, $"wake:{synapse.Name}", Active: true),
            new(hubId, actionId, $"apply:{synapse.Name}", Active: true),
            new(hubId, candidateId, $"candidate:preview-{synapse.Name}", Active: false),
            new(hubId, hubId, $"{synapse.Name} [refused: policy_guard]", Active: false),
        };
        return new BrainSceneNode(nodes, synapses, hubId) { PauseRotation = true };
    }

    private static BrainGraphNode CreateHubNode(string stateNodeId, string stateLabel, string alias, int opTotal, string coreStatus, int clampedPct)
        => new(
            Id: stateNodeId, Label: stateLabel, Uri: $"state://{alias}/{stateNodeId}", Kind: "initial",
            X: 0, Y: 0, Z: 0,
            Status: string.Create(CultureInfo.InvariantCulture, $"{coreStatus} · {clampedPct}%"),
            Subtitle: string.Create(CultureInfo.InvariantCulture, $"{opTotal} transition(s) · {clampedPct}% pass"));

    private static void PlaceTriggerColumn(
        string alias, IReadOnlyList<string> triggers, string stateNodeId, int clampedPct,
        List<BrainGraphNode> nodes, List<BrainGraphSynapse> synapses)
    {
        for (var t = 0; t < triggers.Count; t++)
        {
            var trigger = triggers[t];
            var triggerId = $"trigger:{t}:{trigger}";
            nodes.Add(new BrainGraphNode(
                triggerId, trigger, $"signal://{alias}/{trigger}", "unit",
                -250, CenteredY(t, triggers.Count, 112.0), 0,
                string.Create(CultureInfo.InvariantCulture, $"active · {clampedPct}%"), "Trigger Signal"));
            synapses.Add(new BrainGraphSynapse(triggerId, stateNodeId, trigger, Active: true));
        }
    }

    private static void PlaceOutcomeColumn(
        string alias, string stateNodeId, string[] operations, IReadOnlyList<string> candidates, IReadOnlyList<string> events,
        string coreStatus, int clampedPct, List<BrainGraphNode> nodes, List<BrainGraphSynapse> synapses)
    {
        var total = operations.Length + candidates.Count;
        var eventSubtitle = events.Count > 0 ? string.Join(", ", events) : "Accepted path";
        for (var i = 0; i < operations.Length; i++)
        {
            var op = operations[i];
            var nextId = $"next:{i}:{op}";
            var kind = op.Contains("Verify", StringComparison.OrdinalIgnoreCase) ? "verify" : "state";
            nodes.Add(new BrainGraphNode(
                nextId, op, $"state://{alias}/{nextId}", kind,
                250, CenteredY(i, total, 108.0), 0,
                string.Create(CultureInfo.InvariantCulture, $"{coreStatus} · {clampedPct}%"), eventSubtitle));
            synapses.Add(new BrainGraphSynapse(stateNodeId, nextId, op, Active: true));
        }
        for (var c = 0; c < candidates.Count; c++)
        {
            var cand = candidates[c];
            var candId = $"candidate:{c}:{cand}";
            nodes.Add(new BrainGraphNode(
                candId, cand, $"state://{alias}/{candId}", "worktree",
                250, CenteredY(operations.Length + c, total, 108.0), 0,
                string.Create(CultureInfo.InvariantCulture, $"standby · {clampedPct}%"), "Candidate approval path"));
            synapses.Add(new BrainGraphSynapse(stateNodeId, candId, $"candidate:{cand}", Active: false));
        }
    }

    private static List<BrainGraphNode> PlaceLayeredStates(UiStateGraphSnapshot snapshot, int clampedPct)
    {
        const int maxRows = 4;
        var nodes = new List<BrainGraphNode>(snapshot.States.Length);
        var currentBaseX = 0.0;
        foreach (var depthGroup in snapshot.States.GroupBy(s => s.Depth).OrderBy(g => g.Key))
        {
            var siblings = depthGroup.ToList();
            var subColumns = Math.Max(1, (int)Math.Ceiling(siblings.Count / (double)maxRows));
            for (var idx = 0; idx < siblings.Count; idx++)
            {
                var st = siblings[idx];
                var subCol = idx / maxRows;
                var rowsHere = Math.Min(maxRows, siblings.Count - (subCol * maxRows));
                var isInitial = st.Depth == 0 && idx == 0;
                var status = !snapshot.IsHealthy ? $"error · {clampedPct}%" : (isInitial ? $"done · {clampedPct}%" : $"active · {clampedPct}%");
                nodes.Add(new BrainGraphNode(
                    st.Id, st.Label, $"state://{snapshot.Name}/{st.Id}", isInitial ? "initial" : "state",
                    currentBaseX + (subCol * 230.0), CenteredY(idx % maxRows, rowsHere, 124.0), 0,
                    status, string.Create(CultureInfo.InvariantCulture, $"depth {st.Depth} · {clampedPct}%")));
            }
            currentBaseX += subColumns * 230.0;
        }
        return nodes;
    }

    private static double CenteredY(int index, int count, double step)
        => (index - ((Math.Max(1, count) - 1) / 2.0)) * step;
}
