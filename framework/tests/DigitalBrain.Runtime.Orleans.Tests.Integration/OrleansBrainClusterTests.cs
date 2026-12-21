using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DigitalBrain.Plasticity;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.TestingHost;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

[SignalContract("test.int.ask@1")]
public sealed record IntegrationAskSignal(string Text) : Signal, ITextSignal
{
    public static SignalTypeId ContractId { get; } = new("test.int.ask@1");

    public override SignalTypeId TypeId => ContractId;
}

[SignalContract("test.int.mid@1")]
public sealed record IntegrationMidSignal(string Text) : Signal, ITextSignal
{
    public static SignalTypeId ContractId { get; } = new("test.int.mid@1");

    public override SignalTypeId TypeId => ContractId;
}

[SignalContract("test.int.reply@1")]
public sealed record IntegrationReplySignal(string Text) : Signal, ITextSignal
{
    public static SignalTypeId ContractId { get; } = new("test.int.reply@1");

    public override SignalTypeId TypeId => ContractId;
}

[SignalContract("test.int.note@1")]
public sealed record IntegrationNoteSignal(string Text) : Signal, ITextSignal
{
    public static SignalTypeId ContractId { get; } = new("test.int.note@1");

    public override SignalTypeId TypeId => ContractId;
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(IntegrationAskSignal))]
[JsonSerializable(typeof(IntegrationMidSignal))]
[JsonSerializable(typeof(IntegrationReplySignal))]
[JsonSerializable(typeof(IntegrationNoteSignal))]
public sealed partial class IntegrationTestSignalJsonContext : JsonSerializerContext;

public sealed class DigitalBrainTestSiloConfigurator : ISiloConfigurator
{
    public void Configure(ISiloBuilder siloBuilder)
    {
        _ = siloBuilder.UseDigitalBrainOrleans(registry =>
        {
            _ = registry
                .RegisterSignal<IntegrationAskSignal>(IntegrationAskSignal.ContractId.Value, IntegrationTestSignalJsonContext.Default)
                .RegisterSignal<IntegrationMidSignal>(IntegrationMidSignal.ContractId.Value, IntegrationTestSignalJsonContext.Default)
                .RegisterSignal<IntegrationReplySignal>(IntegrationReplySignal.ContractId.Value, IntegrationTestSignalJsonContext.Default)
                .RegisterSignal<IntegrationNoteSignal>(IntegrationNoteSignal.ContractId.Value, IntegrationTestSignalJsonContext.Default);
        });
    }
}

public sealed class OrleansClusterFixture : IAsyncLifetime
{
    public TestCluster Cluster { get; private set; } = null!;

    public IServiceProvider SiloServices => ((InProcessSiloHandle)Cluster.Primary!).SiloHost.Services;

    public async ValueTask InitializeAsync()
    {
        var builder = new TestClusterBuilder(1);
        _ = builder.AddSiloBuilderConfigurator<DigitalBrainTestSiloConfigurator>();
        Cluster = builder.Build();
        await Cluster.DeployAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Cluster is not null)
        {
            await Cluster.StopAllSilosAsync();
            await Cluster.DisposeAsync();
        }
    }
}

public sealed class OrleansBrainClusterTests(OrleansClusterFixture fixture) : IClassFixture<OrleansClusterFixture>
{
    private OrleansBrainFactory Factory => fixture.SiloServices.GetRequiredService<OrleansBrainFactory>();

    private IBrainPersistenceStore Store => fixture.SiloServices.GetRequiredService<IBrainPersistenceStore>();

    private ISignalStream SignalStream => fixture.SiloServices.GetRequiredService<ISignalStream>();

    [Fact]
    public async Task AskAsync_MultiHopPropagation_RunsThroughNeuronActivationGrains()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-hop-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var sensorId = new NeuronId(brainId, new NeuronType("sensor"), new NeuronKey("s1"));
        var motorId = new NeuronId(brainId, new NeuronType("motor"), new NeuronKey("m1"));

        await brain.MountAsync(new RelayNeuron(sensorId, static s => new IntegrationMidSignal($"{((IntegrationAskSignal)s.Payload).Text}->mid")), ct);
        await brain.MountAsync(new RelayNeuron(motorId, static s => new IntegrationReplySignal($"{((IntegrationMidSignal)s.Payload).Text}->reply")), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("ext-sensor"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(sensorId), new SignalContractSpecification(IntegrationAskSignal.ContractId), new SynapseWeight(0.9f)), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("sensor-motor"), NeuronSpecifications.ForNeuron(sensorId), NeuronSpecifications.ForNeuron(motorId), new SignalContractSpecification(IntegrationMidSignal.ContractId), new SynapseWeight(0.9f)), ct);

        var reply = await brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("ping"), ct: ct);
        Assert.Equal("ping->mid->reply", reply.Text);
    }

    [Fact]
    public async Task VetoSynapse_BlocksLowerAuthorityRing_AndEphemeralDoesNotPolluteWal()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-veto-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var importedId = new NeuronId(brainId, new NeuronType("imported"), new NeuronKey("m1"));
        var fired = false;

        await brain.MountAsync(new ImportedNeuron(importedId, () => fired = true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("ext-imp"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(importedId), new SignalContractSpecification(IntegrationAskSignal.ContractId), new SynapseWeight(0.9f), AuthorityRing.Imported), ct);
        await brain.ConnectAsync(new VetoSynapse(new SynapseId("owner-veto"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(importedId), new SignalContractSpecification(IntegrationAskSignal.ContractId), "policy-block", AuthorityRing.Owner), ct);

        var results = new List<SignalEnvelope>();
        await foreach (var env in brain.StimulateAsync(new IntegrationAskSignal("blocked"), ct: ct))
        {
            results.Add(env);
        }

        Assert.False(fired);
        Assert.Contains(results, static e => e.Payload is SynapseVetoed);
        var vetoWal = await Store.ReadSignalWalAsync(new SignalStreamTopic(brainId, SynapseVetoed.ContractId), 0L, ct: ct);
        Assert.Empty(vetoWal);
    }

    [Fact]
    public async Task OnStream_StreamsDurableSignalsAndResumesFromCommittedCursor()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-stream-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var sub = new SubscriptionId("durable-sub-1");

        await brain.PublishAsync(new IntegrationNoteSignal("first"), ct);
        await brain.PublishAsync(new IntegrationNoteSignal("second"), ct);

        var firstBatch = await ReadCountAsync(brain.On<IntegrationNoteSignal>(subscriptionId: sub, ct: ct), 2, ct);
        Assert.Equal(["first", "second"], [.. firstBatch.Select(static e => e.Signal.Text)]);
        await SignalStream.CommitCursorAsync(new SignalStreamTopic(brainId, IntegrationNoteSignal.ContractId), sub, firstBatch[1].Cursor, ct);

        await brain.PublishAsync(new IntegrationNoteSignal("third"), ct);
        var resumed = await ReadCountAsync(brain.On<IntegrationNoteSignal>(subscriptionId: sub, ct: ct), 1, ct);
        Assert.Equal("third", resumed[0].Signal.Text);
        Assert.True(resumed[0].Cursor > firstBatch[1].Cursor);
    }

    [Fact]
    public async Task FeedbackAsync_AppliesThreeFactorPlasticityOnPlasticSynapse()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-plastic-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var motorId = new NeuronId(brainId, new NeuronType("motor"), new NeuronKey("m1"));
        var synapseId = new SynapseId("plastic-1");

        await brain.MountAsync(new RelayNeuron(motorId, static _ => new IntegrationReplySignal("ok")), ct);
        await brain.ConnectAsync(new PlasticWeightedSynapse(synapseId, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(motorId), new SignalContractSpecification(IntegrationAskSignal.ContractId), new SynapseWeight(0.5f)), ct);

        var traceId = new CausalTraceId("trace-plastic-1");
        await foreach (var _ in brain.StimulateAsync(new IntegrationAskSignal("go"), new StimulusOptions(TraceId: traceId), ct)) { }

        await brain.FeedbackAsync(traceId, new OutcomeValence(0.8f), ct);
        var deltas = brain.GetLearnedDeltas();
        Assert.True(deltas.TryGetValue(synapseId, out var delta) && delta > 0f);
    }

    private static async Task<List<BrainEvent<TSignal>>> ReadCountAsync<TSignal>(
        IAsyncEnumerable<BrainEvent<TSignal>> stream,
        int count,
        CancellationToken ct) where TSignal : Signal
    {
        var list = new List<BrainEvent<TSignal>>(count);
        await foreach (var item in stream.WithCancellation(ct))
        {
            list.Add(item);
            if (list.Count >= count) { break; }
        }

        return list;
    }

    private sealed class RelayNeuron(NeuronId id, Func<SignalEnvelope, Signal> map) : NeuronBase(id)
    {
        protected override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield return map(stimulus);
        }
    }

    private sealed class ImportedNeuron(NeuronId id, Action onFire) : INeuron
    {
        public NeuronId Id { get; } = id;

        public AuthorityRing Ring => AuthorityRing.Imported;

        public async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            onFire();
            yield return new IntegrationReplySignal("should-not-fire");
        }
    }
}
