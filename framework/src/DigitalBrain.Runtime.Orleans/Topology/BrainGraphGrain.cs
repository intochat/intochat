using System.Globalization;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Thinking;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Topology;

[Alias("DigitalBrain.Runtime.Orleans.Topology.IBrainGraphGrain")]
internal interface IBrainGraphGrain : IGrainWithStringKey
{
    [Alias("RegisterNeuronAsync")]
    Task RegisterNeuronAsync(string neuronId, float? thresholdOverride);

    [Alias("UnregisterNeuronAsync")]
    Task<bool> UnregisterNeuronAsync(string neuronId);

    [Alias("ConnectAsync")]
    Task ConnectAsync(OrleansTypedPayload synapse);

    [Alias("DisconnectAsync")]
    Task<bool> DisconnectAsync(string synapseId);

    [Alias("GetSynapsesAsync")]
    Task<OrleansTypedPayload[]> GetSynapsesAsync();

    [Alias("StepAsync")]
    Task<OrleansActivatedTarget[]> StepAsync(
        string causeId,
        OrleansActiveImpulse[] impulses,
        int hopDepth,
        int maxFrontier);

    [Alias("LearnAsync")]
    Task LearnAsync(string causeId, float valence);

    [Alias("DeactivateNowAsync")]
    Task DeactivateNowAsync();
}

[BrainAffinePlacement]
internal sealed class BrainGraphGrain(
    IBrainPersistenceStore store,
    OrleansJsonCodec codec,
    IOptions<BrainOptions>? defaultOptions = null) : Grain, IBrainGraphGrain, IAsyncDisposable
{
    private readonly ResonanceBrainEngine _engine = new(defaultOptions?.Value ?? new BrainOptions());
    private BrainId _brainId;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _brainId = BrainId.Parse(this.GetPrimaryKeyString(), CultureInfo.InvariantCulture);
        var neurons = await store.LoadNeuronsAsync(_brainId, cancellationToken);
        foreach (var neuron in neurons)
        {
            await _engine.RegisterNeuronAsync(neuron.Id, neuron.ThresholdOverride, cancellationToken);
        }

        var synapses = await store.LoadSynapsesAsync(_brainId, cancellationToken);
        foreach (var record in synapses)
        {
            var decoded = codec.DecodeSynapse(new OrleansTypedPayload(record.TypeName, record.SynapseUtf8));
            await _engine.ConnectAsync(decoded, cancellationToken);
        }

        await base.OnActivateAsync(cancellationToken);
    }

    public async Task RegisterNeuronAsync(string neuronId, float? thresholdOverride)
    {
        var id = ParseOwnedNeuronId(neuronId);
        await store.UpsertNeuronAsync(_brainId, new PersistedNeuronRecord(id, thresholdOverride));
        await _engine.RegisterNeuronAsync(id, thresholdOverride);
    }

    public async Task<bool> UnregisterNeuronAsync(string neuronId)
    {
        var id = ParseOwnedNeuronId(neuronId);
        var deleted = await store.DeleteNeuronAsync(_brainId, id);
        var removed = await _engine.UnregisterNeuronAsync(id);
        return deleted || removed;
    }

    public async Task ConnectAsync(OrleansTypedPayload synapse)
    {
        var decoded = codec.DecodeSynapse(synapse);
        await store.UpsertSynapseAsync(_brainId, new PersistedSynapseRecord(decoded.Id, synapse.TypeName, synapse.Utf8Json));
        await _engine.ConnectAsync(decoded);
    }

    public async Task<bool> DisconnectAsync(string synapseId)
    {
        if (!SynapseId.TryParse(synapseId, CultureInfo.InvariantCulture, out var id)) { return false; }
        var deleted = await store.DeleteSynapseAsync(_brainId, id);
        var removed = await _engine.DisconnectAsync(id);
        return deleted || removed;
    }

    public async Task<OrleansTypedPayload[]> GetSynapsesAsync()
    {
        var synapses = await _engine.GetSynapsesAsync();
        var encoded = new OrleansTypedPayload[synapses.Count];
        for (var i = 0; i < synapses.Count; i++)
        {
            encoded[i] = codec.EncodeSynapse(synapses[i]);
        }

        return encoded;
    }

    public async Task<OrleansActivatedTarget[]> StepAsync(
        string causeId,
        OrleansActiveImpulse[] impulses,
        int hopDepth,
        int maxFrontier)
    {
        ArgumentNullException.ThrowIfNull(impulses);
        if (impulses.Length == 0) { return []; }
        var cause = CauseId.Parse(causeId, CultureInfo.InvariantCulture);
        var decoded = DecodeImpulses(impulses);
        var targets = await _engine.StepAsync(cause, decoded, hopDepth, maxFrontier);
        return EncodeTargets(targets);
    }

    public async Task LearnAsync(string causeId, float valence)
    {
        var cause = CauseId.Parse(causeId, CultureInfo.InvariantCulture);
        await _engine.LearnAsync(cause, Outcome.FromValence(valence));
        var synapses = await _engine.GetSynapsesAsync();
        for (var i = 0; i < synapses.Count; i++)
        {
            var payload = codec.EncodeSynapse(synapses[i]);
            await store.UpsertSynapseAsync(
                _brainId,
                new PersistedSynapseRecord(synapses[i].Id, payload.TypeName, payload.Utf8Json));
        }
    }

    public Task DeactivateNowAsync()
    {
        DeactivateOnIdle();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    private NeuronId ParseOwnedNeuronId(string neuronId)
    {
        var id = NeuronId.Parse(neuronId, CultureInfo.InvariantCulture);
        if (id.Brain != _brainId)
        {
            throw new ArgumentException($"Neuron '{id}' belongs to brain '{id.Brain}', not '{_brainId}'.", nameof(neuronId));
        }

        return id;
    }

    private ActiveImpulse[] DecodeImpulses(OrleansActiveImpulse[] impulses)
    {
        var decoded = new ActiveImpulse[impulses.Length];
        for (var i = 0; i < impulses.Length; i++)
        {
            var item = impulses[i];
            var cause = CauseId.Parse(item.CauseId, CultureInfo.InvariantCulture);
            NeuronId? source = item.SourceNeuronId is not null
                ? NeuronId.Parse(item.SourceNeuronId, CultureInfo.InvariantCulture)
                : null;
            var signal = codec.DecodeSignal(item.Signal);
            decoded[i] = new ActiveImpulse(new Impulse<Signal>(cause, source, signal), item.Activation);
        }

        return decoded;
    }

    private OrleansActivatedTarget[] EncodeTargets(ReadOnlyMemory<ActivatedTarget> targets)
    {
        var span = targets.Span;
        var encoded = new OrleansActivatedTarget[span.Length];
        for (var i = 0; i < span.Length; i++)
        {
            var target = span[i];
            var signalsSpan = target.Signals.Span;
            var encodedSignals = new OrleansTypedPayload[signalsSpan.Length];
            for (var s = 0; s < signalsSpan.Length; s++)
            {
                encodedSignals[s] = codec.EncodeSignal(signalsSpan[s]);
            }

            encoded[i] = new OrleansActivatedTarget(target.NeuronId.ToString(), target.Activation, encodedSignals);
        }

        return encoded;
    }
}
