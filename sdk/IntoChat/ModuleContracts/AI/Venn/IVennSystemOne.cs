using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Venn;

[GenerateSerializer, Alias("ai.venn.precedent")]
public sealed record VennPrecedent(
    [property: Id(0)] string Id, [property: Id(1)] string Domain, [property: Id(2)] string ContextSummary,
    [property: Id(3)] float[] Embedding, [property: Id(4)] string Action, [property: Id(5)] double OutcomeScore,
    [property: Id(6)] DateTimeOffset RecordedAt);

[GenerateSerializer, Alias("ai.venn.prototype")]
public sealed record VennClassPrototype(
    [property: Id(0)] string Action, [property: Id(1)] float[] Centroid,
    [property: Id(2)] int SampleCount, [property: Id(3)] double MeanOutcome);

[GenerateSerializer, Alias("ai.venn.state")]
public sealed record VennSystemOneState(
    [property: Id(0)] int Version = 0, [property: Id(1)] int CompiledVersion = 0, [property: Id(2)] double AbstentionThreshold = 0.55,
    [property: Id(3)] VennPrecedent[] Precedents = null!, [property: Id(4)] VennClassPrototype[] Prototypes = null!)
{ public VennSystemOneState() : this(0, 0, 0.55, [], []) { } }

[GenerateSerializer, Alias("ai.venn.choice-result")]
public sealed record VennChoiceResult(
    [property: Id(0)] string? ChosenAction, [property: Id(1)] double Confidence,
    [property: Id(2)] bool Abstained, [property: Id(3)] Dictionary<string, double> Scores);

[GenerateSerializer, Alias("ai.venn.score-result")]
public sealed record VennScoreResult(
    [property: Id(0)] double PredictedScore, [property: Id(1)] double Confidence,
    [property: Id(2)] bool Abstained, [property: Id(3)] int PrecedentCount);

[GenerateSerializer, Alias("ai.venn.noul-result")]
public sealed record VennNoulResult([property: Id(0)] bool Positive, [property: Id(1)] double Probability, [property: Id(2)] bool Abstained);

[Signal("ai.venn.precedent-recorded")]
public sealed record VennPrecedentRecorded(string NeuronKey, int Version, string Domain, string Action, double OutcomeScore) : Signal;

[Signal("ai.venn.head-compiled")]
public sealed record VennHeadCompiled(string NeuronKey, int CompiledVersion, int PrototypeCount, int PrecedentCount) : Signal;

[NeuronAlias("ai.venn"), DefaultNeuronType("ai.venn")]
public interface IVennSystemOne
{
    static NeuronId DefaultKey(BrainId brain, string key = "default") => new(brain, "ai.venn", key);

    Task<VennSystemOneState> RecordOutcome(string domain, string contextSummary, float[] embedding, string action, double outcomeScore = 1.0);
    Task<VennSystemOneState> LearnFromText(string domain, string contextText, string action, double outcomeScore = 1.0, bool autoCompile = true);
    Task<VennSystemOneState> CompileHead(double? abstentionThreshold = null);
    [Orleans.Concurrency.ReadOnly] Task<VennChoiceResult> Choose(float[] queryEmbedding, string[]? candidateActions = null);
    [Orleans.Concurrency.ReadOnly] Task<VennChoiceResult> ChooseForText(string contextText, string[]? candidateActions = null);
    [Orleans.Concurrency.ReadOnly] Task<VennScoreResult> Score(float[] queryEmbedding);
    [Orleans.Concurrency.ReadOnly] Task<VennScoreResult> ScoreForText(string contextText);
    [Orleans.Concurrency.ReadOnly] Task<VennNoulResult> Noul(float[] queryEmbedding, string positiveAction);
    [Orleans.Concurrency.ReadOnly] Task<VennNoulResult> NoulForText(string contextText, string positiveAction);
    [Orleans.Concurrency.ReadOnly] Task<VennSystemOneState> ReadStatus();
}
