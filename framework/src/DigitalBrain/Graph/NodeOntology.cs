using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace DigitalBrain.Graph;

/// <summary>Cognitive topological role of a knot inside the Graph B working arena (<c>doc2 §4</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KnotKind>))]
public enum KnotKind : byte
{
    Sensory = 0,
    ContextRay = 1,
    Rule = 2,
    Abstraction = 3,
}

/// <summary>Sensory &amp; generative modality taxonomy (<c>doc2 §4 KnotModality</c>).</summary>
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

/// <summary>
/// Universal cognitive unit ("Fired Together, Tied Together"): a topological intersection where
/// content-addressed sensory anchors, <see cref="ContextKnot"/> rays, and weighted <see cref="SynapticEdge"/>s converge.
/// </summary>
public interface IKnot
{
    string Id { get; }
    KnotModality Modality { get; }
    int Level { get; }
    float Activation { get; }
}

/// <summary>Cache-aligned flat knot header inside the two-tier CSR Graph B working arena (32 bytes fixed, zero heap refs).</summary>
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

/// <summary>Sidecar cold metadata for a knot slot (kept out of the hot 32-byte propagation stride).</summary>
internal struct CsrKnotMeta
{
    public KnotKind Kind { get; set; }
    public byte HierarchyLevel { get; set; }
    public ushort Flags { get; set; }
    public string Id { get; set; }
    public string? Modality { get; set; }
    public string? Anchor { get; set; }
}

/// <summary>Contiguous cache-friendly knot slot projection for external callers and snapshots.</summary>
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

/// <summary>Directed weighted synaptic edge (16 bytes fixed: positive excitatory or negative <c>-1.0f</c> inhibitory forgetting edge).</summary>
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

/// <summary>Parameters governing Graph B sparse wave resonance and anti-seizure homeostatic Hebbian plasticity.</summary>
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

/// <summary>Emergent connected component of mutually resonant knots extracted after a wave settles.</summary>
public sealed record StablePattern(
    string PatternId,
    IReadOnlyList<string> KnotIds,
    float MeanActivation,
    float InternalCohesion,
    int HierarchyLevel);

/// <summary>Temporal &amp; environmental context anchor binding an experience without duplicating shared basis knots.</summary>
public sealed record ContextKnot(
    string ContextId,
    long TimestampUnixMs,
    string Modality,
    string EnvironmentAnchor);

/// <summary>Serializable generative rule descriptor compressed from recurring stable patterns (<c>doc2 §4</c>).</summary>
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

/// <summary>Result of a single 3-hop sparse wave propagation tick on Graph B.</summary>
public sealed record ResonanceWaveResult(
    long Tick,
    IReadOnlyList<(string KnotId, float Activation)> ActiveKnots,
    IReadOnlyList<StablePattern> Patterns,
    double ActiveRatio,
    double FractalDimension,
    int ConvergenceHops = 0);

/// <summary>Context supplied to an <see cref="IGenerativeKnot"/> evaluation (<c>doc2 §4</c>).</summary>
public sealed record ResonanceEvaluationContext(
    string BrainId,
    string Utterance,
    long Seed,
    long TimestampUnixMs,
    KnotModality Modality,
    string EnvironmentAnchor,
    IReadOnlyDictionary<string, string> Bindings,
    IReadOnlyDictionary<string, float> ActiveFrontier);

/// <summary>Planned capability call produced by an <see cref="IGenerativeKnot"/>.</summary>
public sealed record GenerativeToolCall(string ToolName, string ArgumentsJson);

/// <summary>Outcome of evaluating an <see cref="IGenerativeKnot"/> (either Abstain or Execute).</summary>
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

/// <summary>
/// First-class fractal generative knot (<c>doc2 §2.3 &amp; §4</c>): Level-0 sensory/CAS anchors, Level-1 rules,
/// and Level-(N+1) <see cref="CompositeGenerativeKnot"/> workflows that compose child <see cref="IGenerativeKnot"/>s.
/// </summary>
public interface IGenerativeKnot : IKnot
{
    float VerificationScore { get; }
    RuleExpression Descriptor { get; }
    ValueTask<GenerativeKnotResult> EvaluateAsync(ResonanceEvaluationContext context, CancellationToken ct = default);
}

/// <summary>
/// Level-(N+1) Fractal Composition (<c>doc2 Layer 5</c>): invokes ordered child <see cref="IGenerativeKnot"/>s
/// so higher-order workflows compose lower-level skills without duplicating step definitions.
/// </summary>
public sealed class CompositeGenerativeKnot(
    string id,
    int level,
    IReadOnlyList<IGenerativeKnot> children,
    RuleExpression descriptor) : IGenerativeKnot
{
    public string Id { get; } = id;
    public KnotModality Modality => KnotModality.StablePattern;
    public int Level { get; } = Math.Max(2, level);
    public float Activation { get; set; } = 1.0f;
    public RuleExpression Descriptor { get; } = descriptor;
    public float VerificationScore => Descriptor.VerificationScore;
    public IReadOnlyList<IGenerativeKnot> Children { get; } = children;

    public async ValueTask<GenerativeKnotResult> EvaluateAsync(ResonanceEvaluationContext context, CancellationToken ct = default)
    {
        if (Children.Count == 0)
        {
            return GenerativeKnotResult.Abstain();
        }

        var calls = new List<GenerativeToolCall>(Children.Count * 2);
        var summaries = new List<string>(Children.Count);
        foreach (var child in Children)
        {
            var step = await child.EvaluateAsync(context, ct).ConfigureAwait(false);
            if (step.Abstained)
            {
                return GenerativeKnotResult.Abstain();
            }

            calls.AddRange(step.PlannedCalls);
            if (!string.IsNullOrWhiteSpace(step.ResponseText))
            {
                summaries.Add(step.ResponseText);
            }
        }

        return GenerativeKnotResult.Execute(calls, string.Join(' ', summaries));
    }
}
