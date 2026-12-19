using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Venn;

[Neuron("ai.venn")]
internal sealed class VennSystemOneNeuron(
    IMemoryEmbedder? embedder = null,
    ProcrustesCompassAligner? aligner = null,
    TimeProvider? clock = null) : Neuron<VennSystemOneState>, IVennSystemOne
{
    private readonly PrototypeDecisionKernel _kernel = new(embedder, aligner, clock);

    public async Task<VennSystemOneState> LearnFromText(
        string domain,
        string contextText,
        string action,
        double outcomeScore = 1.0,
        bool autoCompile = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextText);
        var vector = await _kernel.EmbedTextAsync(contextText).ConfigureAwait(true);
        var state = await RecordOutcome(domain, contextText, vector, action, outcomeScore).ConfigureAwait(true);
        return autoCompile ? await CompileHead().ConfigureAwait(true) : state;
    }

    public async Task<VennSystemOneState> RecordOutcome(
        string domain,
        string contextSummary,
        float[] embedding,
        string action,
        double outcomeScore = 1.0)
    {
        var next = _kernel.AppendPrecedent(State, domain, contextSummary, embedding, action, outcomeScore);
        var last = next.Precedents[^1];
        await Save(next, new VennPrecedentRecorded(Id.FullKey(), next.Version, last.Domain, last.Action, last.OutcomeScore));
        return next;
    }

    public async Task<VennSystemOneState> CompileHead(double? abstentionThreshold = null)
    {
        var next = _kernel.CompilePrototypes(State, abstentionThreshold);
        await Save(next, new VennHeadCompiled(Id.FullKey(), next.CompiledVersion, next.Prototypes.Length, next.Precedents.Length));
        return next;
    }

    public Task<VennChoiceResult> Choose(float[] queryEmbedding, string[]? candidateActions = null)
        => Task.FromResult(_kernel.Choose(State, queryEmbedding, candidateActions));

    public async Task<VennChoiceResult> ChooseForText(string contextText, string[]? candidateActions = null)
        => await Choose(await _kernel.EmbedTextAsync(contextText).ConfigureAwait(true), candidateActions).ConfigureAwait(true);

    public async Task<VennScoreResult> ScoreForText(string contextText)
        => await Score(await _kernel.EmbedTextAsync(contextText).ConfigureAwait(true)).ConfigureAwait(true);

    public async Task<VennNoulResult> NoulForText(string contextText, string positiveAction)
        => await Noul(await _kernel.EmbedTextAsync(contextText).ConfigureAwait(true), positiveAction).ConfigureAwait(true);

    public Task<VennScoreResult> Score(float[] queryEmbedding)
        => Task.FromResult(_kernel.Score(State, queryEmbedding));

    public Task<VennNoulResult> Noul(float[] queryEmbedding, string positiveAction)
        => Task.FromResult(_kernel.Noul(State, queryEmbedding, positiveAction));

    public Task<VennSystemOneState> ReadStatus() => Task.FromResult(State);
}
