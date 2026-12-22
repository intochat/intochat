namespace DigitalBrain.Engine.Synapses;

public readonly record struct ResonanceSynapseContext(
    Impulse<Signal> Impulse,
    float SourceActivation,
    NeuronId Target,
    float TargetThreshold,
    int HopDepth);

public readonly record struct ResonanceSynapseEffect(
    float Current = 0f,
    bool Veto = false,
    bool TrackLearning = false)
{
    public static ResonanceSynapseEffect None => default;
    public static ResonanceSynapseEffect Block => new(0f, Veto: true, TrackLearning: false);
    public static ResonanceSynapseEffect Conduct(float current, bool trackLearning = false) => new(current, false, trackLearning);
}

public interface IResonanceSynapse : ISynapse
{
    ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context);

    IResonanceSynapse Adapt(Outcome outcome, float contribution, float learningRate) => this;
}
