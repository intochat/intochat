using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Creator;

public sealed record Selection(string Kind, string Id)
{
    public const string Node = "node", Edge = "edge", Pulse = "pulse";
    public const string SynapsePrefix = "synapse:";

    public static Selection? Parse(string? key) => key switch
    {
        null or "" => null,
        _ when key.StartsWith("node:", StringComparison.Ordinal) => new(Node, key["node:".Length..]),
        _ when key.StartsWith("edge:", StringComparison.Ordinal) => new(Edge, key),
        _ when key.StartsWith("pulse:", StringComparison.Ordinal) => key.Length > "pulse:".Length ? new(Pulse, key["pulse:".Length..]) : null,
        _ => new(Node, key),
    };

    public string GraphKey => Kind switch
    {
        Node when Id.StartsWith(SynapsePrefix, StringComparison.Ordinal) => Id,
        Node => BrainGraph.NodeKey(Id),
        Pulse => BrainGraph.PulseKey(Id),
        _ => Id,
    };
}

public sealed record Inspection(string Kind, string Id)
{
    public static readonly Inspection None = new("", "");

    public string? Alias { get; init; }
    public string? State { get; init; }
    public string? View { get; init; }
    public InspectedFile[] Files { get; init; } = [];
    public TraceEntry[] Signals { get; init; } = [];
    public TraceHop[] Hops { get; init; } = [];
    public string? Notice { get; init; }
    public CreatorSynapseDefinition? Synapse { get; init; }
    public DeployedSource? DeployedUnit { get; init; }
    public UiStateGraphSnapshot? IntrospectedGraph { get; init; }
    public double? ScenarioPassRate { get; init; }
    public string? FailureSummary { get; init; }

    public string? FileText(string path)
        => Array.Find(Files, file => string.Equals(file.Path, path, StringComparison.Ordinal))?.Text;

    public IReadOnlyDictionary<string, string> FileMap()
        => Files.ToDictionary(static file => file.Path, static file => file.Text, StringComparer.Ordinal);

    public static InspectedFile[] FilesOf(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return [.. files.OrderBy(static file => file.Key, StringComparer.Ordinal).Select(static file => new InspectedFile(file.Key, file.Value))];
    }
}

public sealed record InspectedFile(string Path, string Text);

public sealed record TraceHop(
    long Sequence,
    string Publisher,
    string Alias,
    string Address,
    string? Cause,
    int Depth,
    DateTimeOffset At,
    string Payload,
    string? FlowId);

public enum CreatorSynapseForm { Reaction, Flow, Workflow, Agent, CodeBlock, App }

public sealed record CreatorSynapseDefinition(
    string Id,
    CreatorSynapseForm Form,
    string Name,
    string Description,
    int Runs,
    string? LastRun);

public sealed record CreatorObservatorySummary(
    double System1OffloadPercent = 0.0,
    double FractalDimension = 0.0,
    int PromotedRuleCount = 0,
    int KnotCount = 0,
    string? LatestEvalSkillId = null,
    double? LatestEvalPassAt1 = null,
    double? LatestEvalBaselinePassAt1 = null,
    double? LatestEvalEce = null,
    double? LatestEvalOffloadRatio = null,
    bool LatestEvalPassed = false,
    string? ExportedBundleStatus = null)
{
    public static readonly CreatorObservatorySummary Empty = new();
}
