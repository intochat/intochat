using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Decisions;

[Signal("ai.decision.stimulus")]
public sealed record DecisionStimulus(
    string Domain,
    string ContextText,
    string[] CandidateActions,
    float[]? FeatureVector = null,
    string? VectorRepresentation = null,
    bool AllowEscalation = false) : DigitalBrain.Signal;

[Signal("ai.decision.made")]
public sealed record DecisionMade(
    string Domain,
    string ChosenAction,
    double Confidence,
    string Source,
    double ElapsedMs) : DigitalBrain.Signal;

[Signal("ai.decision.abstained")]
public sealed record DecisionAbstained(
    string Domain,
    string Reason,
    double BestScore) : DigitalBrain.Signal;

[Signal("ai.decision.outcome")]
public sealed record DecisionOutcome(
    string Domain,
    string ContextText,
    string Action,
    double OutcomeScore,
    float[]? FeatureVector = null,
    string? VectorRepresentation = null) : DigitalBrain.Signal;

[GenerateSerializer, Alias("ai.decision.result")]
public sealed record DecisionGateResult(
    [property: Id(0)] bool Abstained,
    [property: Id(1)] string? ChosenAction,
    [property: Id(2)] double Confidence,
    [property: Id(3)] string Source,
    [property: Id(4)] double ElapsedMs,
    [property: Id(5)] bool IsCalibrated)
{
    public DecisionGateResult() : this(true, null, 0d, "abstain", 0d, false) { }
}

[GenerateSerializer, Alias("ai.decision.outcome-result")]
public sealed record DecisionOutcomeResult(
    [property: Id(0)] string Domain,
    [property: Id(1)] int GateVersion,
    [property: Id(2)] int OutcomesSinceCompile,
    [property: Id(3)] bool TriggeredRecompile,
    [property: Id(4)] string? CompiledHeadId,
    [property: Id(5)] int AutoCompileVersion)
{
    public DecisionOutcomeResult() : this("", 0, 0, false, null, 0) { }
}

[GenerateSerializer, Alias("ai.decision.compiled-head")]
public sealed record CompiledDecisionHeadDto(
    [property: Id(0)] string HeadId,
    [property: Id(1)] string Domain,
    [property: Id(2)] string HeadKind,
    [property: Id(3)] string VectorTagProfile,
    [property: Id(4)] int ReaderRevision,
    [property: Id(5)] string Representation,
    [property: Id(6)] int Dimensions,
    [property: Id(7)] string[] Actions,
    [property: Id(8)] float[] Weights,
    [property: Id(9)] float[] Biases,
    [property: Id(10)] float Temperature,
    [property: Id(11)] float AbstentionThreshold,
    [property: Id(12)] double ReportEce,
    [property: Id(13)] bool IsCalibrated,
    [property: Id(14)] string WeightsSha256)
{
    public CompiledDecisionHeadDto() : this("", "", "", "", 1, "", 0, [], [], [], 1.0f, 0.5f, 0d, false, "") { }

    [property: Id(15)] public string? OwnerSkillId { get; init; }
}

[GenerateSerializer, Alias("ai.decision.batch-item")]
public sealed record DecisionBatchMatch(
    [property: Id(0)] CompiledDecisionHeadDto Head,
    [property: Id(1)] DecisionGateResult Result)
{
    public DecisionBatchMatch() : this(new CompiledDecisionHeadDto(), new DecisionGateResult()) { }
}

[GenerateSerializer, Alias("ai.decision.batch-result")]
public sealed record DecisionBatchResult(
    [property: Id(0)] DecisionBatchMatch? BestMatch,
    [property: Id(1)] DecisionBatchMatch[] Matches,
    [property: Id(2)] int MaxCompiledVersion,
    [property: Id(3)] double ElapsedMs)
{
    public DecisionBatchResult() : this(null, [], 0, 0d) { }
}

/// <summary>
/// Fast-path SIMD Venn decision gate evaluating domain stimuli against calibrated compiled heads
/// with explicit abstention and outcome-driven recompilation.
/// </summary>
[NeuronAlias("ai.decision-gate"), DefaultNeuronType("ai.decision-gate"), DefaultNeuronKey(DefaultKey)]
[Description("Fast-path System-1 Venn decision gate with calibrated abstention, outcome recording, and head compilation.")]
public interface IDecisionGate
{
    const string DefaultKey = "main";

    [ReadOnlyCall, Description("Evaluate candidate actions for a domain stimulus in sub-millisecond SIMD fast path or abstain.")]
    Task<DecisionGateResult> EvaluateAsync(
        DecisionStimulus stimulus,
        CancellationToken ct = default);

    [ReadOnlyCall, Description("Evaluate all compatible mounted and compiled heads for a turn in a single sub-millisecond SIMD batch without Jev escalation.")]
    async Task<DecisionBatchResult> EvaluateBatchAsync(
        string contextText,
        float[]? featureVector = null,
        string? vectorRepresentation = null,
        bool includeEngineeringDomains = true,
        bool allowEscalation = false,
        CancellationToken ct = default)
    {
        _ = await ReadHeadsAsync(ct).ConfigureAwait(false);
        return new DecisionBatchResult(null, [], 0, 0d);
    }

    [Description("Record an observed decision outcome score to update the outcome slab and calibration statistics.")]
    Task RecordOutcomeAsync(
        DecisionOutcome outcome,
        CancellationToken ct = default);

    [Description("Record an observed decision outcome (+1.0/-1.0) and return recompilation & calibration receipt metadata.")]
    async Task<DecisionOutcomeResult> RecordOutcomeWithReceiptAsync(
        DecisionOutcome outcome,
        CancellationToken ct = default)
    {
        await RecordOutcomeAsync(outcome, ct).ConfigureAwait(false);
        return new DecisionOutcomeResult(
            Domain: outcome.Domain,
            GateVersion: 0,
            OutcomesSinceCompile: 0,
            TriggeredRecompile: false,
            CompiledHeadId: null,
            AutoCompileVersion: 0);
    }

    [Description("Compile and calibrate a new decision head for the specified domain from recorded outcomes.")]
    Task<CompiledDecisionHeadDto> CompileHeadAsync(
        string domain,
        CancellationToken ct = default);

    [ReadOnlyCall, Description("Read all compiled decision heads held by this brain's gate.")]
    Task<CompiledDecisionHeadDto[]> ReadHeadsAsync(CancellationToken ct = default);

    [Description("Mount or replace an overlay skill decision head and optional prototype outcome vectors for zero-shot execution.")]
    Task MountSkillHeadAsync(
        string skillId,
        CompiledDecisionHeadDto head,
        float[]? prototypeVectors = null,
        string[]? prototypeActions = null,
        CancellationToken ct = default) => Task.CompletedTask;

    [Description("Remove any mounted overlay skill decision head and prototypes belonging to the specified skill.")]
    Task RemoveSkillHeadAsync(
        string skillId,
        CancellationToken ct = default) => Task.CompletedTask;

    [Description("Toggle non-destructive inhibition on all decision heads belonging to the specified skill.")]
    Task InhibitSkillHeadAsync(
        string skillId,
        bool inhibited,
        CancellationToken ct = default) => Task.CompletedTask;
}
