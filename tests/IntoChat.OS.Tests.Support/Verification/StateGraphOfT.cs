using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public sealed record StateGraphState<TState>(
    string Id,
    int Index,
    int Depth,
    string Label,
    TState State,
    string Fingerprint) where TState : class;

public sealed class StateGraph<TState>(
    IReadOnlyList<StateGraphState<TState>> states,
    IReadOnlyList<StateGraphTransition> transitions,
    IReadOnlyList<ExplorerViolation> violations,
    bool truncated) where TState : class
{
    private readonly StateGraph _inner = new(
        typeof(TState).Name,
        typeof(TState).FullName ?? typeof(TState).Name,
        [.. states.Select(static s => new StateGraphNode(s.Id, s.Index, s.Depth, s.Label, s.Fingerprint))],
        transitions,
        violations,
        truncated);

    public IReadOnlyList<StateGraphState<TState>> States { get; } = states;
    public IReadOnlyList<StateGraphTransition> Transitions => _inner.Transitions;
    public IReadOnlyList<StateGraphTransition> AcceptedTransitions => _inner.AcceptedTransitions;
    public IReadOnlyList<StateGraphTransition> RejectedTransitions => _inner.RejectedTransitions;
    public IReadOnlyList<ExplorerViolation> Violations => _inner.Violations;
    public bool Truncated => _inner.Truncated;
    public bool IsHealthy => _inner.IsHealthy;

    public StateGraph ToStateGraph() => _inner;

    public static implicit operator StateGraph(StateGraph<TState> graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ToStateGraph();
    }

    public StateGraph<TState> EnsureHealthy()
    {
        if (Violations.Count == 0)
        {
            return this;
        }

        var lines = Violations.Select(static v => $"[{v.StateId} ({v.StateLabel})] {v.Kind} '{v.Name}': {v.Message}");
        throw new InvalidOperationException(
            $"AggregateExplorer<{typeof(TState).Name}> found {Violations.Count} violation(s):{Environment.NewLine}{string.Join(Environment.NewLine, lines)}");
    }

    public BrainSceneNode ToScene(string? selectedStateId = null, bool includeRejectedSelfLoops = false)
        => _inner.ToScene(selectedStateId, includeRejectedSelfLoops);

    public string ToDot() => _inner.ToDot();
}
