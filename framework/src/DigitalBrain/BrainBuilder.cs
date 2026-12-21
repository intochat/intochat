using DigitalBrain.Configuration;
using DigitalBrain.Information;
using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Streams;
using DigitalBrain.Topology;

namespace DigitalBrain;

public sealed class BrainBuilder
{
    private readonly BrainId _brainId;
    private BrainConfig _config;
    private INeuronRuntime? _neuronRuntime;
    private ISynapseGraph? _synapseGraph;
    private ISignalPropagator? _propagator;
    private ISynapsePlasticity? _plasticity;
    private ISignalStream? _signalStream;
    private IInformationStore? _informationStore;
    private TimeProvider? _timeProvider;

    public BrainBuilder(BrainId brainId, BrainConfig? config = null)
    {
        if (string.IsNullOrEmpty(brainId.Value))
        {
            throw new ArgumentException("BrainBuilder requires a valid BrainId.", nameof(brainId));
        }

        _brainId = brainId;
        _config = config ?? BrainConfig.Default;
    }

    public BrainBuilder Configure(Func<BrainConfig, BrainConfig> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _config = configure(_config) ?? throw new InvalidOperationException("BrainConfig transform cannot return null.");
        return this;
    }

    public BrainBuilder WithConfig(BrainConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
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

    public BrainBuilder WithInformationStore(IInformationStore informationStore)
    {
        ArgumentNullException.ThrowIfNull(informationStore);
        _informationStore = informationStore;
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
        _config.EnsureValid();
        return new Brain(
            id: _brainId,
            config: _config,
            neuronRuntime: _neuronRuntime ?? new InMemoryNeuronRuntime(),
            synapseGraph: _synapseGraph ?? new InMemorySynapseGraph(),
            propagator: _propagator ?? new SignalPropagator(),
            plasticity: _plasticity ?? new EligibilityTracePlasticity(_config.Plasticity),
            signalStream: _signalStream ?? new InMemorySignalStream(_config.Streams),
            informationStore: _informationStore ?? new InMemoryInformationStore(),
            timeProvider: _timeProvider ?? TimeProvider.System);
    }
}
