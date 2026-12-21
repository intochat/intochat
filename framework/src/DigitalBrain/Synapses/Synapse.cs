using System.Text.Json.Serialization;

namespace DigitalBrain;

public readonly record struct SynapseContext(
    SignalEnvelope Stimulus,
    float SourceActivation,
    NeuronDescriptor Target,
    int HopDepth);

public readonly record struct SynapseEffect(
    float Current = 0f,
    bool Veto = false,
    bool TrackLearning = false)
{
    public static SynapseEffect None => default;

    public static SynapseEffect Block => new(Veto: true);

    public static SynapseEffect Conduct(float current, bool trackLearning = false)
        => new(current, false, trackLearning);
}

public interface ISynapse
{
    SynapseId Id { get; }

    NeuronTarget Source { get; }

    NeuronTarget Target { get; }

    SynapseEffect Evaluate(in SynapseContext context);

    ISynapse Adapt(float reward, float contribution, float learningRate) => this;
}

public sealed record Synapse : ISynapse
{
    [JsonConstructor]
    public Synapse(
        SynapseId id,
        NeuronTarget source,
        NeuronTarget target,
        float baseWeight,
        float learnedDelta = 0f,
        bool canLearn = false,
        string? signalType = null)
    {
        if (id.IsEmpty) { throw new ArgumentException("Synapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (!float.IsFinite(baseWeight) || MathF.Abs(baseWeight) <= 1e-6f || baseWeight is < -1f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(baseWeight), "BaseWeight must be a non-zero finite value in [-1, 1].");
        }

        if (!float.IsFinite(learnedDelta)) { throw new ArgumentOutOfRangeException(nameof(learnedDelta)); }
        Id = id;
        Source = source;
        Target = target;
        BaseWeight = baseWeight;
        LearnedDelta = Math.Clamp(learnedDelta, -2f, 2f);
        CanLearn = canLearn;
        SignalType = signalType;
    }

    public SynapseId Id { get; }

    public NeuronTarget Source { get; }

    public NeuronTarget Target { get; }

    public float BaseWeight { get; }

    public float LearnedDelta { get; }

    public bool CanLearn { get; }

    public string? SignalType { get; }

    [JsonIgnore]
    public float EffectiveWeight => Math.Clamp(BaseWeight + LearnedDelta, -1f, 1f);

    public SynapseEffect Evaluate(in SynapseContext context)
    {
        if (SignalType is not null && !string.Equals(context.Stimulus.SignalType, SignalType, StringComparison.Ordinal))
        {
            return SynapseEffect.None;
        }

        var current = context.SourceActivation * EffectiveWeight;
        return MathF.Abs(current) <= 1e-6f ? SynapseEffect.None : SynapseEffect.Conduct(current, CanLearn);
    }

    public ISynapse Adapt(float reward, float contribution, float learningRate)
    {
        if (!CanLearn) { return this; }
        var step = learningRate * reward * contribution * (1f - MathF.Abs(EffectiveWeight));
        var nextEffective = Math.Clamp(EffectiveWeight + step, -1f, 1f);
        var nextDelta = nextEffective - BaseWeight;
        return MathF.Abs(nextDelta - LearnedDelta) <= 1e-6f
            ? this
            : new Synapse(Id, Source, Target, BaseWeight, nextDelta, CanLearn, SignalType);
    }
}

public sealed record VetoSynapse : ISynapse
{
    [JsonConstructor]
    public VetoSynapse(SynapseId id, NeuronTarget source, NeuronTarget target, string? signalType = null)
    {
        if (id.IsEmpty) { throw new ArgumentException("VetoSynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        Id = id;
        Source = source;
        Target = target;
        SignalType = signalType;
    }

    public SynapseId Id { get; }

    public NeuronTarget Source { get; }

    public NeuronTarget Target { get; }

    public string? SignalType { get; }

    public SynapseEffect Evaluate(in SynapseContext context)
        => SignalType is null || string.Equals(context.Stimulus.SignalType, SignalType, StringComparison.Ordinal)
            ? SynapseEffect.Block
            : SynapseEffect.None;
}
