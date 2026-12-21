using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Streams;
using DigitalBrain.Topology;
using Microsoft.Extensions.Options;

namespace DigitalBrain;

public sealed class BrainBuilder
{
    private readonly BrainId _brainId;
    private BrainOptions _options;
    private INeuronRuntime? _neuronRuntime;
    private ISynapseGraph? _synapseGraph;
    private ISignalPropagator? _propagator;
    private ISynapsePlasticity? _plasticity;
    private ISignalStream? _signalStream;
    private TimeProvider? _timeProvider;

    public BrainBuilder(BrainId brainId, IOptions<BrainOptions>? options = null)
    {
        if (string.IsNullOrEmpty(brainId.Value))
        {
            throw new ArgumentException("BrainBuilder requires a valid BrainId.", nameof(brainId));
        }

        _brainId = brainId;
        _options = options?.Value ?? new BrainOptions();
    }

    public BrainBuilder Configure(Action<BrainOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_options);
        return this;
    }

    public BrainBuilder WithOptions(IOptions<BrainOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Value);
        _options = options.Value;
        return this;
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

    public IBrain Build()
    {
        var validated = BrainDomainOptionsValidator.FreezeOrThrow(_options, _brainId.Value);
        var wrappedOptions = Options.Create(_options);
        var clock = _timeProvider ?? TimeProvider.System;

        return new Brain(
            id: _brainId,
            settings: validated,
            neuronRuntime: _neuronRuntime ?? new InMemoryNeuronRuntime(wrappedOptions),
            synapseGraph: _synapseGraph ?? new InMemorySynapseGraph(wrappedOptions),
            propagator: _propagator ?? new SignalPropagator(wrappedOptions, clock),
            plasticity: _plasticity ?? new EligibilityTracePlasticity(wrappedOptions),
            signalStream: _signalStream ?? new InMemorySignalStream(wrappedOptions),
            timeProvider: clock);
    }
}
