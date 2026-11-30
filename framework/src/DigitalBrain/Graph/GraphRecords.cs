namespace DigitalBrain.Graph;

/// <summary>What a graph node is.</summary>
public enum GraphNodeKind : byte
{
    /// <summary>The brain itself.</summary>
    Brain,
    /// <summary>A neuron instance.</summary>
    Neuron,
    /// <summary>An app neuron.</summary>
    App,
    /// <summary>An app operation (<c>[On]</c>).</summary>
    Operation,
    /// <summary>An app reaction (<c>[On("source")]</c>).</summary>
    Reaction,
    /// <summary>A neuron contract.</summary>
    Contract,
    /// <summary>A signal type.</summary>
    Signal,
    /// <summary>A connection neuron.</summary>
    Connection,
    /// <summary>A memory fact.</summary>
    Fact,
    /// <summary>A memory entity.</summary>
    Entity,
    /// <summary>A node of another brain: only its key prefix is known.</summary>
    External,
    /// <summary>A durable task in the work graph.</summary>
    Task,
    /// <summary>One step in a task's pipeline.</summary>
    Step,
    /// <summary>An active or completed agent or job run.</summary>
    Run,
}

/// <summary>What a graph edge means, from its source to its target.</summary>
public enum GraphEdgeKind : byte
{
    /// <summary>Brain owns neuron; app owns operation or reaction.</summary>
    Owns,
    /// <summary>Neuron implements contract.</summary>
    Implements,
    /// <summary>Neuron or app calls contract or neuron.</summary>
    Calls,
    /// <summary>Subscriber holds a synapse on publisher.</summary>
    Subscribes,
    /// <summary>Publisher publishes signal type.</summary>
    Publishes,
    /// <summary>Grantee may call target.</summary>
    Grants,
    /// <summary>Fact or entity relates to fact or entity.</summary>
    Relates,
    /// <summary>Fact mentions neuron, app or connection.</summary>
    Mentions,
    /// <summary>Parent task owns a child subtask.</summary>
    Subtask,
    /// <summary>Source task or step must complete before target can run.</summary>
    Blocks,
    /// <summary>Run is actively working on target task, step or app.</summary>
    WorksOn,
    /// <summary>Task step executes a capability contract.</summary>
    Executes,
    /// <summary>Task or run produced a target app, file or fact.</summary>
    Produced,
}

/// <summary>
/// The graph in compressed sparse row form. Node <c>i</c> has the out-edges <c>Col[RowStart[i]..RowStart[i+1])</c>
/// with kinds <c>EdgeKinds</c> and weights <c>Weights</c> at the same positions. Immutable once built.
/// </summary>
/// <param name="Revision">The revision of the source state this snapshot was built from.</param>
/// <param name="Ids">Node ids.</param>
/// <param name="Kinds">Node kinds, by node index.</param>
/// <param name="Labels">Short labels, by node index.</param>
/// <param name="RowStart">Edge offsets, one per node plus one.</param>
/// <param name="Col">Edge targets, by edge index.</param>
/// <param name="EdgeKinds">Edge kinds, by edge index.</param>
/// <param name="Weights">Edge weights, by edge index.</param>
public sealed record GraphSnapshot(
    long Revision,
    string[] Ids,
    GraphNodeKind[] Kinds,
    string[] Labels,
    int[] RowStart,
    int[] Col,
    GraphEdgeKind[] EdgeKinds,
    float[] Weights)
{
    /// <summary>How many nodes the snapshot has.</summary>
    public int NodeCount => Ids.Length;

    /// <summary>How many edges the snapshot has.</summary>
    public int EdgeCount => Col.Length;

    /// <summary>The index of <paramref name="id"/>, or -1.</summary>
    public int IndexOf(string id) => Array.IndexOf(Ids, id);
}

/// <summary>A path through the graph.</summary>
/// <param name="Nodes">The node ids, from the start to the end.</param>
/// <param name="Edges">The edge kinds between consecutive nodes.</param>
public sealed record GraphPath(string[] Nodes, GraphEdgeKind[] Edges);
