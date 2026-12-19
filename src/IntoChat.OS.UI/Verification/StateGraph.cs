using System.Text;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class SampleAttribute(params object?[] values) : Attribute
{
    public IReadOnlyList<object?> Values { get; } = values ?? [null];
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Method, Inherited = true)]
public sealed class InvariantAttribute(string? message = null) : Attribute
{
    public string? Message { get; } = message;
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class IgnoreExploreAttribute : Attribute;

public sealed record StateGraphNode(
    string Id,
    int Index,
    int Depth,
    string Label,
    string Fingerprint);

public sealed record StateGraphTransition(
    string FromId,
    string ToId,
    string Command,
    bool Accepted,
    IReadOnlyList<string> Signals,
    IReadOnlyList<string> BrokenRules,
    IReadOnlyList<string> Messages);

public sealed record ExplorerViolation(
    string StateId,
    string StateLabel,
    string Kind,
    string Name,
    string Message);

public interface IStateGraphExplorer
{
    StateGraph? Explore(string targetTypeName, int maxStates = 32);
}

public sealed class StateGraph(
    string name,
    string typeName,
    IReadOnlyList<StateGraphNode> states,
    IReadOnlyList<StateGraphTransition> transitions,
    IReadOnlyList<ExplorerViolation> violations,
    bool truncated)
{
    public string Name { get; } = name;
    public string TypeName { get; } = typeName;
    public IReadOnlyList<StateGraphNode> States { get; } = states;
    public IReadOnlyList<StateGraphTransition> Transitions { get; } = transitions;
    public IReadOnlyList<StateGraphTransition> AcceptedTransitions { get; } = [.. transitions.Where(static t => t.Accepted)];
    public IReadOnlyList<StateGraphTransition> RejectedTransitions { get; } = [.. transitions.Where(static t => !t.Accepted)];
    public IReadOnlyList<ExplorerViolation> Violations { get; } = violations;
    public bool Truncated { get; } = truncated;
    public bool IsHealthy => Violations.Count == 0;

    public BrainSceneNode ToScene(string? selectedStateId = null, bool includeRejectedSelfLoops = false)
    {
        var nodes = BuildSceneNodes();
        var synapses = BuildSceneSynapses(includeRejectedSelfLoops);
        return new BrainSceneNode(nodes, synapses, selectedStateId ?? States.FirstOrDefault()?.Id) { PauseRotation = true };
    }

    public string ToDot()
    {
        var sb = new StringBuilder();
        _ = sb.AppendLine($"digraph {Name} {{").AppendLine("  rankdir=LR;");
        foreach (var state in States)
        {
            var shape = state.Index == 0 ? "doublecircle" : "box";
            _ = sb.AppendLine($"  \"{EscapeDot(state.Id)}\" [label=\"{EscapeDot(state.Label)}\", shape={shape}];");
        }
        foreach (var edge in Transitions)
        {
            _ = sb.AppendLine(FormatDotEdge(edge));
        }
        _ = sb.AppendLine("}");
        return sb.ToString();
    }

    private List<BrainGraphNode> BuildSceneNodes()
    {
        const int maxRows = 4;
        const double xStep = 240.0;
        const double yStep = 136.0;
        var nodes = new List<BrainGraphNode>(States.Count);
        var baseX = 0.0;
        foreach (var group in States.GroupBy(static s => s.Depth).OrderBy(static g => g.Key))
        {
            var siblings = group.ToList();
            for (var i = 0; i < siblings.Count; i++)
            {
                nodes.Add(CreateGraphNode(siblings[i], i, siblings.Count, baseX, maxRows, xStep, yStep));
            }
            baseX += Math.Max(1, (int)Math.Ceiling(siblings.Count / (double)maxRows)) * xStep;
        }
        return nodes;
    }

    private BrainGraphNode CreateGraphNode(
        StateGraphNode state,
        int idx,
        int siblingCount,
        double baseX,
        int maxRows,
        double xStep,
        double yStep)
    {
        var subCol = idx / maxRows;
        var rowsHere = Math.Min(maxRows, siblingCount - (subCol * maxRows));
        var y = ((idx % maxRows) - ((rowsHere - 1) / 2.0)) * yStep;
        var status = Violations.Any(v => v.StateId == state.Id) ? "error" : (state.Index == 0 ? "done" : "idle");
        var rejected = Transitions.Count(t => !t.Accepted && t.FromId == state.Id);
        var subtitle = rejected > 0 ? $"depth {state.Depth} · {rejected} guarded" : $"depth {state.Depth}";
        var terminal = !Transitions.Any(t => t.Accepted && t.FromId == state.Id && t.ToId != state.Id);
        return new BrainGraphNode(
            Id: state.Id,
            Label: state.Label,
            Uri: $"state://{Name.ToLowerInvariant()}/{state.Id}",
            Kind: state.Index == 0 ? "initial" : (terminal ? "terminal" : "state"),
            X: baseX + (subCol * xStep),
            Y: y,
            Z: 0,
            Status: status,
            Subtitle: subtitle);
    }

    private List<BrainGraphSynapse> BuildSceneSynapses(bool includeRejectedSelfLoops)
    {
        var synapses = new List<BrainGraphSynapse>(Transitions.Count);
        foreach (var edge in Transitions)
        {
            if (!edge.Accepted && !includeRejectedSelfLoops) { continue; }
            var label = edge.Accepted
                ? (edge.Signals.Count == 0 ? edge.Command : $"{edge.Command} -> {string.Join(", ", edge.Signals)}")
                : $"{edge.Command} [rejected: {string.Join(", ", edge.BrokenRules)}]";
            synapses.Add(new BrainGraphSynapse(edge.FromId, edge.ToId, label, edge.Accepted));
        }
        return synapses;
    }

    private static string FormatDotEdge(StateGraphTransition edge)
    {
        if (edge.Accepted)
        {
            var sig = edge.Signals.Count > 0 ? $" / {string.Join(",", edge.Signals)}" : string.Empty;
            return $"  \"{EscapeDot(edge.FromId)}\" -> \"{EscapeDot(edge.ToId)}\" [label=\"{EscapeDot(edge.Command + sig)}\", color=\"#1D8A5B\"];";
        }
        return $"  \"{EscapeDot(edge.FromId)}\" -> \"{EscapeDot(edge.ToId)}\" [label=\"{EscapeDot($"{edge.Command} [{string.Join(",", edge.BrokenRules)}]")}\", style=dashed, color=\"#C83B3B\"];";
    }

    private static string EscapeDot(string text)
        => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
