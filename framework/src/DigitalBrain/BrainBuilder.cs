using DigitalBrain.Information;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Streams;

namespace DigitalBrain;

public sealed class BrainBuilder
{
    private readonly BrainId _brainId;
    private IContentAddressedStore? _contentStore;
    private ISignalStreamFabric? _streamFabric;
    private ISynapsePlasticityEngine? _plasticityEngine;
    private DecayingMembranePotentialTracker? _membranePotentials;
    private IBrainPersistenceStore? _persistenceStore;
    private TimeProvider? _timeProvider;

    public BrainBuilder(BrainId brainId)
    {
        if (string.IsNullOrEmpty(brainId.Value))
        {
            throw new ArgumentException("BrainBuilder requires a valid BrainId.", nameof(brainId));
        }

        _brainId = brainId;
    }

    public BrainBuilder(string brainId)
        : this(new BrainId(brainId))
    {
    }

    public BrainBuilder WithContentAddressedStore(IContentAddressedStore contentStore)
    {
        ArgumentNullException.ThrowIfNull(contentStore);
        _contentStore = contentStore;
        return this;
    }

    public BrainBuilder WithSignalStreamFabric(ISignalStreamFabric streamFabric)
    {
        ArgumentNullException.ThrowIfNull(streamFabric);
        _streamFabric = streamFabric;
        return this;
    }

    public BrainBuilder WithPlasticityEngine(ISynapsePlasticityEngine plasticityEngine)
    {
        ArgumentNullException.ThrowIfNull(plasticityEngine);
        _plasticityEngine = plasticityEngine;
        return this;
    }

    public BrainBuilder WithMembranePotentialDecay(float exponentialDecayFactor)
    {
        _membranePotentials = new DecayingMembranePotentialTracker(exponentialDecayFactor);
        return this;
    }

    public BrainBuilder WithPersistenceStore(IBrainPersistenceStore persistenceStore)
    {
        ArgumentNullException.ThrowIfNull(persistenceStore);
        _persistenceStore = persistenceStore;
        return this;
    }

    public BrainBuilder WithTimeProvider(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        return this;
    }

    public Brain Build()
        => new(
            id: _brainId,
            contentStore: _contentStore ?? new InMemoryContentAddressedStore(),
            streamFabric: _streamFabric ?? new InMemoryCursorSignalStreamFabric(),
            plasticity: _plasticityEngine ?? new EligibilityTracePlasticityEngine(),
            propagator: new ResonanceWavePropagator(_membranePotentials ?? new DecayingMembranePotentialTracker()),
            timeProvider: _timeProvider ?? TimeProvider.System,
            persistenceStore: _persistenceStore);
}
