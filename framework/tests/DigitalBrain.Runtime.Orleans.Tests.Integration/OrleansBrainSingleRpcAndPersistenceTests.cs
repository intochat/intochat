using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.TestingHost;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed class OrleansBrainSingleRpcAndPersistenceTests
{
    [Fact]
    public async Task AskAsync_CauseMatchesLocalCauseHasher_AndLearnPersistsOnlyDirtySynapsesAndCreatesShortcuts()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new TestClusterBuilder(1);
        _ = builder.AddSiloBuilderConfigurator<TrackingPersistenceSiloConfigurator>();
        await using var cluster = builder.Build();
        await cluster.DeployAsync(ct);
        try
        {
            var services = ((InProcessSiloHandle)cluster.Primary!).SiloHost.Services;
            var factory = services.GetRequiredService<OrleansBrainFactory>();
            var trackingStore = (TrackingBrainPersistenceStore)services.GetRequiredService<IBrainPersistenceStore>();
            var brainId = new BrainId($"brain-dirty-{Guid.NewGuid():N}");
            await using var brain = factory.CreateBrain(brainId);
            await AssertCauseAndIncrementalPersistenceAsync(brain, brainId, trackingStore, ct);
        }
        finally { await cluster.StopAllSilosAsync(ct); }
    }

    private static async Task AssertCauseAndIncrementalPersistenceAsync(
        IBrain brain, BrainId brainId, TrackingBrainPersistenceStore trackingStore, CancellationToken ct)
    {
        var (sensorId, midId, motorId) = (new NeuronId(brainId, "sensor", "s1"), new NeuronId(brainId, "mid", "m1"), new NeuronId(brainId, "motor", "o1"));
        var (fixedId, plasticId) = (new SynapseId("fixed-1"), new SynapseId("plastic-1"));
        await brain.MountAsync(new RelayNeuron(sensorId, static s => new IntegrationMidSignal(((IntegrationAskSignal)s).Text)), ct);
        await brain.MountAsync(new RelayNeuron(midId, static s => new IntegrationMidSignal($"{((IntegrationMidSignal)s).Text}->m")), ct);
        await brain.MountAsync(new RelayNeuron(motorId, static s => new IntegrationReplySignal(((IntegrationMidSignal)s).Text)), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(fixedId, NeuronTarget.All, sensorId, 0.9f, isPlastic: false), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationMidSignal>(plasticId, sensorId, midId, 0.7f, isPlastic: true), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationMidSignal>(new SynapseId("mid-motor"), midId, motorId, 0.9f, isPlastic: false), ct);

        var req = new IntegrationAskSignal("ping");
        var reply = await brain.AskAsync<IntegrationReplySignal>(req, ct);
        Assert.Equal(CauseHasher.FromSignal(req), reply.Cause);

        trackingStore.ClearUpsertLog();
        await brain.LearnAsync(reply.Cause, Outcome.Success, ct);
        var upserted = trackingStore.GetUpsertedSynapseIds(brainId);
        Assert.Contains(plasticId, upserted);
        Assert.DoesNotContain(fixedId, upserted);
        Assert.Contains(upserted, static id => id.Value.StartsWith("stdp:", StringComparison.Ordinal));
    }

    public sealed class TrackingPersistenceSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            _ = siloBuilder
                .ConfigureServices(static services => services.AddSingleton<IBrainPersistenceStore, TrackingBrainPersistenceStore>())
                .UseDigitalBrainOrleans(
                    configureBrain: static options => options with
                    {
                        Learning = options.Learning with { EnableCausalShortcuts = true }
                    },
                    configureRegistry: static registry =>
                    {
                        _ = registry
                            .AddResolver(IntegrationTestSignalJsonContext.Default)
                            .RegisterSignal<IntegrationAskSignal>()
                            .RegisterSignal<IntegrationMidSignal>()
                            .RegisterSignal<IntegrationNoteSignal>()
                            .RegisterSignal<IntegrationReplySignal>();
                    });
        }
    }

    private sealed class TrackingBrainPersistenceStore : IBrainPersistenceStore
    {
        private readonly InMemoryBrainPersistenceStore _inner = new();
        private readonly ConcurrentQueue<(BrainId BrainId, SynapseId SynapseId)> _upserts = new();

        public void ClearUpsertLog()
        {
            while (_upserts.TryDequeue(out _)) { }
        }

        public IReadOnlyList<SynapseId> GetUpsertedSynapseIds(BrainId brainId)
            => [.. _upserts.Where(x => x.BrainId == brainId).Select(static x => x.SynapseId)];

        public ValueTask<IReadOnlyList<PersistedNeuronRecord>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default)
            => _inner.LoadNeuronsAsync(brainId, ct);

        public ValueTask UpsertNeuronAsync(BrainId brainId, PersistedNeuronRecord neuron, CancellationToken ct = default)
            => _inner.UpsertNeuronAsync(brainId, neuron, ct);

        public ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default)
            => _inner.DeleteNeuronAsync(brainId, neuronId, ct);

        public ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
            => _inner.LoadSynapsesAsync(brainId, ct);

        public ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord synapse, CancellationToken ct = default)
        {
            _upserts.Enqueue((brainId, synapse.Id));
            return _inner.UpsertSynapseAsync(brainId, synapse, ct);
        }

        public ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default)
            => _inner.DeleteSynapseAsync(brainId, synapseId, ct);

        public ValueTask<long?> GetStreamCursorAsync(string streamKey, string subscriberId, CancellationToken ct = default)
            => _inner.GetStreamCursorAsync(streamKey, subscriberId, ct);

        public ValueTask CommitStreamCursorAsync(string streamKey, string subscriberId, long cursor, CancellationToken ct = default)
            => _inner.CommitStreamCursorAsync(streamKey, subscriberId, cursor, ct);
    }

    private sealed class RelayNeuron(NeuronId id, Func<Signal, Signal> map) : INeuron
    {
        public NeuronId Id => id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            for (var i = 0; i < signals.Length; i++) { yield return map(signals.Span[i]); }
        }
    }
}
