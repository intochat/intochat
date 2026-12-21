namespace DigitalBrain.Propagation;

public sealed class DecayingMembranePotentialTracker
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NeuronId, float> _subthresholdPotentials = [];
    private readonly DecayFactor _exponentialDecayFactor;

    public DecayingMembranePotentialTracker(DecayFactor? exponentialDecayFactor = null)
    {
        _exponentialDecayFactor = exponentialDecayFactor ?? DecayFactor.DefaultMembrane;
    }

    public DecayFactor ExponentialDecayFactor => _exponentialDecayFactor;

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
                    potentials[i] = _exponentialDecayFactor.ApplyTo(residual);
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
                var crossedThreshold = !isVetoed && neurons[i].Threshold.IsReachedBy(MathF.Tanh(integratedPotentials[i]));
                _subthresholdPotentials[neurons[i].Id] = isVetoed || crossedThreshold
                    ? 0f
                    : MathF.Max(0f, integratedPotentials[i]);
            }
        }
    }
}
