using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace DigitalBrain.Graph;

[JsonConverter(typeof(JsonStringEnumConverter<KnotKind>))]
public enum KnotKind : byte
{
    Sensory = 0,
    ContextRay = 1,
    Rule = 2,
    Abstraction = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<KnotModality>))]
public enum KnotModality : byte
{
    Text = 0,
    Image = 1,
    Audio = 2,
    Video = 3,
    Context = 4,
    Timestamp = 5,
    ToolBinding = 6,
    StablePattern = 7,
    StructuralRef = 8,
}

public interface IKnot
{
    string Id { get; }
    KnotModality Modality { get; }
    int Level { get; }
    float Activation { get; }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CsrKnotSlot
{
    public int IdStringOffset { get; set; }
    public int IdStringLength { get; set; }
    public int StaticEdgeStart { get; set; }
    public int StaticEdgeCount { get; set; }
    public float Activation { get; set; }
    public float BaselineBias { get; set; }
    public long TimestampUnixMs { get; set; }
}

internal struct CsrKnotMeta
{
    public KnotKind Kind { get; set; }
    public byte HierarchyLevel { get; set; }
    public ushort Flags { get; set; }
    public string Id { get; set; }
    public string? Modality { get; set; }
    public string? Anchor { get; set; }
}

public struct KnotSlot
{
    public string Id { get; set; }
    public KnotKind Kind { get; set; }
    public int HierarchyLevel { get; set; }
    public float Activation { get; set; }
    public float BaselineBias { get; set; }
    public long TimestampUnixMs { get; set; }
    public string? Modality { get; set; }
    public string? Anchor { get; set; }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SynapticEdge
{
    public int TargetIndex { get; set; }
    public float Weight { get; set; }
    public int CoActivationCount { get; set; }
    public int LastUpdatedTick { get; set; }

    public long LastFiredTick
    {
        readonly get => LastUpdatedTick;
        set => LastUpdatedTick = (int)Math.Clamp(value, 0, int.MaxValue);
    }
}

public sealed class ResonanceParameters
{
    public int MaxHops { get; set; } = 3;
    public float ActivationThreshold { get; set; } = 0.22f;
    public float MaxActiveFrontierRatio { get; set; } = 0.05f;
    public int MinFrontierFloor { get; set; } = 8;
    public float MaxEdgeWeight { get; set; } = 1.0f;
    public float MinInhibitoryWeight { get; set; } = -1.0f;
    public float RowExcitatoryBudget { get; set; } = 4.0f;
    public float HebbianLearningRate { get; set; } = 0.12f;
    public float PassiveDecayRate { get; set; } = 0.008f;
    public float PatternMergeOverlap { get; set; } = 0.80f;
    public int DeltaCompactionThreshold { get; set; } = 4096;
}

public sealed record StablePattern(
    string PatternId,
    IReadOnlyList<string> KnotIds,
    float MeanActivation,
    float InternalCohesion,
    int HierarchyLevel);

public sealed record ContextKnot(
    string ContextId,
    long TimestampUnixMs,
    string Modality,
    string EnvironmentAnchor);

public sealed record RuleExpression(
    string RuleId,
    string CSharpExpressionSource,
    long Seed,
    IReadOnlyDictionary<string, string> ContextBindings,
    float Score,
    int HierarchyLevel,
    string? CompiledSha256 = null,
    float VerificationScore = 0f,
    string[]? AllowedCapabilities = null);

public sealed record ResonanceWaveResult(
    long Tick,
    IReadOnlyList<(string KnotId, float Activation)> ActiveKnots,
    IReadOnlyList<StablePattern> Patterns,
    double ActiveRatio,
    double FractalDimension,
    int ConvergenceHops = 0);

public sealed record ResonanceEvaluationContext(
    string BrainId,
    string Utterance,
    long Seed,
    long TimestampUnixMs,
    KnotModality Modality,
    string EnvironmentAnchor,
    IReadOnlyDictionary<string, string> Bindings,
    IReadOnlyDictionary<string, float> ActiveFrontier);

public sealed record GenerativeToolCall(string ToolName, string ArgumentsJson);

public sealed record GenerativeKnotResult(
    bool Abstained,
    string? ResponseText,
    IReadOnlyList<GenerativeToolCall> PlannedCalls)
{
    public static GenerativeKnotResult Abstain() => new(true, null, []);

    public static GenerativeKnotResult Reply(string text) => new(false, text, []);

    public static GenerativeKnotResult Execute(IReadOnlyList<GenerativeToolCall> calls, string? summaryText = null)
        => new(false, summaryText, calls);
}

public interface IGenerativeKnot : IKnot
{
    float VerificationScore { get; }
    RuleExpression Descriptor { get; }
    ValueTask<GenerativeKnotResult> EvaluateAsync(ResonanceEvaluationContext context, CancellationToken ct = default);
}
