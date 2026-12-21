using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Streams;
using DigitalBrain.Topology;

namespace DigitalBrain;

public sealed class BrainBuilder
{
    private readonly BrainId _brainId;
    private INeuronRuntime? _neuronRuntime;
    private ISynapseGraph? _synapseGraph;
    private ISignalPropagator? _propagator;
    private ISynapsePlasticity? _plasticity;
    private ISignalStream? _signalStream;
    private TimeProvider? _timeProvider;
    private TimeSpan? _membraneHalfLife;

    public BrainBuilder(BrainId brainId)
    {
        if (string.IsNullOrEmpty(brainId.Value))
        {
            throw new ArgumentException("BrainBuilder requires a valid BrainId.", nameof(brainId));
        }

        _brainId = brainId;
    }

    public BrainBuilder WithNeuronRuntime(INeuronRuntime neuronRuntime)
    {
        ArgumentNullException.ThrowIfNull(neuronRuntime);
        _neuronRuntime = neuronRuntime;
        return this;
    }

    public BrainBuilder WithSynapseGraph(ISynapseGraph synapseGraph)
    {
        ArgumentNullException.ThrowIfNull(synapseGraph);
        _synapseGraph = synapseGraph;
        return this;
    }

    public BrainBuilder WithSignalPropagator(ISignalPropagator propagator)
    {
        ArgumentNullException.ThrowIfNull(propagator);
        _propagator = propagator;
        return this;
    }

    public BrainBuilder WithPlasticity(ISynapsePlasticity plasticity)
    {
        ArgumentNullException.ThrowIfNull(plasticity);
        _plasticity = plasticity;
        return this;
    }

    public BrainBuilder WithSignalStream(ISignalStream signalStream)
    {
        ArgumentNullException.ThrowIfNull(signalStream);
        _signalStream = signalStream;
        return this;
    }

    public BrainBuilder WithTimeProvider(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        return this;
    }

    public BrainBuilder WithMembraneHalfLife(TimeSpan halfLife)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(halfLife, TimeSpan.Zero);
        _membraneHalfLife = halfLife;
        return this;
    }

    public IBrain Build()
    {
        var clock = _timeProvider ?? TimeProvider.System;
        var potentials = new MembranePotentials(clock, _membraneHalfLife);
        return new Brain(
            id: _brainId,
            neuronRuntime: _neuronRuntime ?? new InMemoryNeuronRuntime(),
            synapseGraph: _synapseGraph ?? new InMemorySynapseGraph(),
            propagator: _propagator ?? new SignalPropagator(potentials),
            plasticity: _plasticity ?? new EligibilityTracePlasticity(),
            signalStream: _signalStream ?? new InMemorySignalStream(),
            timeProvider: clock);
    }
}
