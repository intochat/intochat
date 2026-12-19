namespace DigitalBrain.Graph;

public enum GraphNodeKind : byte
{
    Brain,
    Neuron,
    App,
    Operation,
    Reaction,
    Contract,
    Signal,
    Connection,
    Fact,
    Entity,
    External,
    Task,
    Step,
    Run,
}

public enum GraphEdgeKind : byte
{
    Owns,
    Implements,
    Calls,
    Subscribes,
    Publishes,
    Grants,
    Relates,
    Mentions,
    Subtask,
    Blocks,
    WorksOn,
    Executes,
    Produced,
}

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
    public int NodeCount => Ids.Length;

    public int EdgeCount => Col.Length;

    public int IndexOf(string id) => Array.IndexOf(Ids, id);
}

public sealed record GraphPath(string[] Nodes, GraphEdgeKind[] Edges);
