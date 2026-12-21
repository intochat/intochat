using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Topology;

public sealed class SynapseWeightSlot
{
    private float _learnedDelta;

    public SynapseWeightSlot(float baseWeight, float initialLearnedDelta = 0f)
    {
        BaseWeight = Math.Clamp(baseWeight, -1f, 1f);
        _learnedDelta = Math.Clamp(initialLearnedDelta, -2f, 2f);
    }

    public float BaseWeight { get; }

    public float LearnedDelta => Volatile.Read(ref _learnedDelta);

    public float EffectiveWeight => Math.Clamp(BaseWeight + LearnedDelta, -1f, 1f);

    public bool TryAddDelta(float step)
    {
        if (!float.IsFinite(step) || MathF.Abs(step) <= 1e-7f) { return false; }
        var currentDelta = Volatile.Read(ref _learnedDelta);
        var currentEffective = Math.Clamp(BaseWeight + currentDelta, -1f, 1f);
        var nextEffective = Math.Clamp(currentEffective + step, -1f, 1f);
        var nextDelta = nextEffective - BaseWeight;
        if (MathF.Abs(nextDelta - currentDelta) <= 1e-7f) { return false; }
        Volatile.Write(ref _learnedDelta, nextDelta);
        return true;
    }

    public void ScalePositiveEffective(float scale)
    {
        var currentEffective = EffectiveWeight;
        if (currentEffective <= 0f) { return; }
        var nextEffective = Math.Clamp(currentEffective * scale, 0f, 1f);
        Volatile.Write(ref _learnedDelta, nextEffective - BaseWeight);
    }
}

public readonly record struct SynapseRoute(ISynapse Synapse, NeuronDescriptor Target, SynapseWeightSlot? WeightSlot = null)
{
    public float? LiveEffectiveWeight => WeightSlot?.EffectiveWeight;
}

public interface ISynapseGraph
{
    void RegisterNeuron(NeuronDescriptor neuron);

    bool UnregisterNeuron(NeuronId neuronId);

    IReadOnlyList<NeuronDescriptor> GetNeurons();

    bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor);

    void Connect(ISynapse synapse);

    void Set(ISynapse synapse);

    bool TryTransformSynapse(SynapseId synapseId, Func<ISynapse, ISynapse> transform);

    bool ReinforceSynapse(SynapseId synapseId, float deltaStep, float rowExcitatoryBudget = 0f);

    float GetEffectiveWeight(SynapseId synapseId, float fallbackWeight = 0f);

    IReadOnlyDictionary<SynapseId, float> GetLearnedDeltas(PackId? packId = null);

    int DisconnectPack(PackId packId);

    bool Disconnect(SynapseId synapseId);

    bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse);

    IReadOnlyList<ISynapse> GetSynapses();

    IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId);
}
