using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using DigitalBrain.Learning;
using DigitalBrain.Propagation;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Topology;

namespace DigitalBrain.Runtime.Orleans.Topology;

[Alias("DigitalBrain.Runtime.Orleans.Topology.IBrainGraphGrain")]
internal interface IBrainGraphGrain : IGrainWithStringKey
{
    [Alias("RegisterNeuronAsync")]
    Task RegisterNeuronAsync(string neuronId, float effectiveThreshold);

    [Alias("UnregisterNeuronAsync")]
    Task<bool> UnregisterNeuronAsync(string neuronId);

    [Alias("ConnectAsync")]
    Task ConnectAsync(OrleansUtf8Payload synapse);

    [Alias("DisconnectAsync")]
    Task<bool> DisconnectAsync(string synapseId);

    [Alias("GetSynapsesAsync")]
    Task<OrleansUtf8Payload> GetSynapsesAsync();

    [Alias("StepHopAsync")]
    Task<OrleansActivatedNeuron[]> StepHopAsync(
        OrleansActiveStimulus[] hopStimuli,
        int hopDepth,
        int maxFrontier,
        OrleansLearningParams learning);

    [Alias("LearnAsync")]
    Task LearnAsync(string traceId, float reward, OrleansLearningParams learning);
}

[BrainAffinePlacement]
internal sealed class BrainGraphGrain(
    IBrainPersistenceStore store,
    OrleansJsonCodec codec) : Grain, IBrainGraphGrain, IAsyncDisposable
{
    private readonly IBrainPersistenceStore _store = store;
    private readonly OrleansJsonCodec _codec = codec;
    private readonly InMemorySynapseGraph _graph = new();
    private BrainId _brainId;
    private SynapseLearning? _learning;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _brainId = BrainId.Parse(this.GetPrimaryKeyString(), CultureInfo.InvariantCulture);
        var neurons = await _store.LoadNeuronsAsync(_brainId, cancellationToken);
        foreach (var neuron in neurons) { _graph.RegisterNeuron(neuron); }

        var synapses = await _store.LoadSynapsesAsync(_brainId, cancellationToken);
        foreach (var record in synapses)
        {
            await _graph.SetAsync(_codec.Deserialize<ISynapse>(record.SynapseUtf8), cancellationToken);
        }

        await base.OnActivateAsync(cancellationToken);
    }

    public async Task RegisterNeuronAsync(string neuronId, float effectiveThreshold)
    {
        var id = ParseOwnedNeuronId(neuronId);
        var descriptor = new NeuronDescriptor(id, effectiveThreshold);
        await _store.UpsertNeuronAsync(_brainId, descriptor);
        _graph.RegisterNeuron(descriptor);
    }

    public async Task<bool> UnregisterNeuronAsync(string neuronId)
    {
        var id = ParseOwnedNeuronId(neuronId);
        var deleted = await _store.DeleteNeuronAsync(_brainId, id);
        var removed = _graph.UnregisterNeuron(id);
        return deleted || removed;
    }

    public async Task ConnectAsync(OrleansUtf8Payload synapse)
    {
        var decoded = _codec.Decode<ISynapse>(synapse);
        if (_graph.TryGetSynapse(decoded.Id, out _))
        {
            throw new InvalidOperationException($"Synapse '{decoded.Id}' is already connected.");
        }

        await _store.UpsertSynapseAsync(_brainId, new PersistedSynapseRecord(decoded.Id, synapse.Utf8Json));
        await _graph.ConnectAsync(decoded);
    }

    public async Task<bool> DisconnectAsync(string synapseId)
    {
        if (string.IsNullOrEmpty(synapseId) || !_graph.TryGetSynapse(synapseId, out _)) { return false; }
        _ = await _store.DeleteSynapseAsync(_brainId, synapseId);
        return await _graph.DisconnectAsync(synapseId);
    }

    public Task<OrleansUtf8Payload> GetSynapsesAsync()
    {
        var synapses = _graph.GetSynapses();
        var array = synapses as ISynapse[] ?? [.. synapses];
        return Task.FromResult(_codec.Encode(array));
    }

    public Task<OrleansActivatedNeuron[]> StepHopAsync(
        OrleansActiveStimulus[] hopStimuli,
        int hopDepth,
        int maxFrontier,
        OrleansLearningParams learning)
    {
        ArgumentNullException.ThrowIfNull(hopStimuli);
        if (hopStimuli.Length == 0) { return Task.FromResult(Array.Empty<OrleansActivatedNeuron>()); }

        var decoded = new ActiveStimulus[hopStimuli.Length];
        for (var i = 0; i < hopStimuli.Length; i++)
        {
            decoded[i] = new ActiveStimulus(_codec.Decode<SignalEnvelope>(hopStimuli[i].Envelope), hopStimuli[i].SourceActivation);
        }

        _learning ??= new SynapseLearning(ToOptions(learning));
        var frontier = SignalPropagator.StepHop(_graph, _learning, decoded, hopDepth, maxFrontier);
        return Task.FromResult(MapFrontier(frontier));
    }

    public async Task LearnAsync(string traceId, float reward, OrleansLearningParams learning)
    {
        var options = ToOptions(learning);
        _learning ??= new SynapseLearning(options);
        await _learning.ApplyRewardAsync(traceId, reward, new PersistingGraphAdapter(this), options);
    }

    public ValueTask DisposeAsync() => _graph.DisposeAsync();

    private static LearningOptions ToOptions(OrleansLearningParams learning)
        => new()
        {
            Rate = learning.Rate,
            HopDecay = learning.HopDecay,
            MaxRetainedTraces = learning.MaxRetainedTraces,
        };

    private NeuronId ParseOwnedNeuronId(string neuronId)
    {
        var id = NeuronId.Parse(neuronId, CultureInfo.InvariantCulture);
        if (id.Brain != _brainId)
        {
            throw new ArgumentException($"Neuron '{id}' belongs to brain '{id.Brain}', not '{_brainId}'.", nameof(neuronId));
        }

        return id;
    }

    private OrleansActivatedNeuron[] MapFrontier(IReadOnlyList<ActivatedNeuron> frontier)
    {
        var mapped = new OrleansActivatedNeuron[frontier.Count];
        for (var i = 0; i < frontier.Count; i++)
        {
            var neuron = frontier[i];
            var triggers = new OrleansUtf8Payload[neuron.TriggeringStimuli.Count];
            for (var j = 0; j < neuron.TriggeringStimuli.Count; j++)
            {
                triggers[j] = _codec.Encode(neuron.TriggeringStimuli[j]);
            }

            mapped[i] = new OrleansActivatedNeuron(
                neuron.NeuronId.ToString(),
                neuron.ActivationScore,
                _codec.Encode(neuron.PrimaryStimulus),
                triggers);
        }

        return mapped;
    }

    private sealed class PersistingGraphAdapter(BrainGraphGrain owner) : ISynapseGraph
    {
        public void RegisterNeuron(NeuronDescriptor neuron) => owner._graph.RegisterNeuron(neuron);

        public bool UnregisterNeuron(NeuronId neuronId) => owner._graph.UnregisterNeuron(neuronId);

        public bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor)
            => owner._graph.TryGetNeuron(neuronId, out descriptor);

        public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
            => owner._graph.ConnectAsync(synapse, ct);

        public async ValueTask SetAsync(ISynapse synapse, CancellationToken ct = default)
        {
            var utf8 = owner._codec.Serialize(synapse);
            await owner._store.UpsertSynapseAsync(owner._brainId, new PersistedSynapseRecord(synapse.Id, utf8), ct);
            await owner._graph.SetAsync(synapse, ct);
        }

        public ValueTask<bool> DisconnectAsync(string synapseId, CancellationToken ct = default)
            => owner._graph.DisconnectAsync(synapseId, ct);

        public bool TryGetSynapse(string synapseId, [NotNullWhen(true)] out ISynapse? synapse)
            => owner._graph.TryGetSynapse(synapseId, out synapse);

        public IReadOnlyList<ISynapse> GetSynapses() => owner._graph.GetSynapses();

        public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
            => owner._graph.ResolveOutgoingRoutes(publisherId);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
