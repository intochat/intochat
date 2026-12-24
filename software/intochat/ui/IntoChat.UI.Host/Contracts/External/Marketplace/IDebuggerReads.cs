using IntoChat.Contracts;
using IntoChat.Modules.Apps.Trace;

namespace IntoChat.Modules.Apps
{
    public sealed record BrainTopologyNode(string Id, string Label, string Role)
    {
        public const string ControlTypePrefix = "control.";

        public const string UnitRole = "unit";

        public const string AppRole = "app";

        public const string ScriptRole = "script";

        public const string ControlRole = "control";

        public const string RelateRole = "relate";

        public const string KernelRole = "kernel";

        public const string UnitStateKey = "default";

        public string? Subtitle { get; init; }

        public string? Status { get; init; }

        public long? Cursor { get; init; }

        public long? Head { get; init; }
    }

    public sealed record BrainTopologyEdge(string SourceId, string TargetId, string SignalType, string Kind);

    public sealed record RelateGraphSummary(
        bool IsAvailable,
        int NodeCount,
        int RelationshipCount,
        IReadOnlyDictionary<string, int> LabelCounts);

    public sealed record BrainTopology(IReadOnlyList<BrainTopologyNode> Nodes, IReadOnlyList<BrainTopologyEdge> Edges)
    {
        public RelateGraphSummary? RelateGraph { get; init; }
    }
}

namespace IntoChat.Modules.Apps.Debugger
{
    [NeuronAlias("creator.reads"), DefaultNeuronType("creator.reads"), DefaultNeuronKey(DefaultKey)]
    public interface IDebuggerReads
    {
        const string DefaultKey = "creator/reads";

        const int MaxSignals = 200;

        const int Window = 5000;

        static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "creator.reads", DefaultKey);

        [Orleans.Concurrency.ReadOnly]
        Task<string?> State(string alias);

        [Orleans.Concurrency.ReadOnly]
        Task<string?> View(string alias);

        [Orleans.Concurrency.ReadOnly]
        Task<TracePage> Signals(string alias, string? publisher, int limit);

        [Orleans.Concurrency.ReadOnly]
        Task<TracePage> Failures(string alias, int limit);

        [Orleans.Concurrency.ReadOnly]
        Task<TraceEntry?> Failing(string alias);

        [Orleans.Concurrency.ReadOnly]
        Task<BrainTopology> Topology();

        [Orleans.Concurrency.ReadOnly]
        Task<bool> Loaded(string alias);

        [Orleans.Concurrency.ReadOnly]
        Task<long> Head();
    }
}
