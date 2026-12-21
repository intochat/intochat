namespace DigitalBrain.Propagation;

public sealed class DecayingMembranePotentialTracker
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NeuronId, float> _subthresholdPotentials = [];
    private readonly float _exponentialDecayFactor;

    public DecayingMembranePotentialTracker(float exponentialDecayFactor = 0.60f)
    {
        _exponentialDecayFactor = Math.Clamp(exponentialDecayFactor, 0f, 0.99f);
    }

    public float ExponentialDecayFactor => _exponentialDecayFactor;

    public float[] PullExponentiallyDecayedPotentials(IReadOnlyList<INeuron> neurons)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        var potentials = new float[neurons.Count];
        lock (_gate)
        {
            for (var i = 0; i < neurons.Count; i++)
            {
                if (_subthresholdPotentials.TryGetValue(neurons[i].Id, out var residual))
                {
                    potentials[i] = residual * _exponentialDecayFactor;
                }
            }
        }

        return potentials;
    }

    public void CommitPostStepPotentials(
        IReadOnlyList<INeuron> neurons,
        ReadOnlySpan<float> integratedPotentials,
        IReadOnlySet<int> vetoedNeuronIndices)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(vetoedNeuronIndices);
        lock (_gate)
        {
            for (var i = 0; i < neurons.Count; i++)
            {
                var isVetoed = vetoedNeuronIndices.Contains(i);
                var crossedThreshold = !isVetoed && MathF.Tanh(integratedPotentials[i]) >= neurons[i].ActivationThreshold;
                _subthresholdPotentials[neurons[i].Id] = isVetoed || crossedThreshold
                    ? 0f
                    : MathF.Max(0f, integratedPotentials[i]);
            }
        }
    }
}
