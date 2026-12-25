using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Topology;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.TestingHost;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

[GenerateSerializer, Immutable]
public sealed record PingSignal([property: Id(0)] string Text) : Signal;

[GenerateSerializer, Immutable]
public sealed record PongSignal([property: Id(0)] string Text) : Signal;

[GenerateSerializer]
public sealed class CounterState
{
    [Id(0)]
    public int Count { get; set; }

    [Id(1)]
    public List<string> Seen { get; set; } = [];
}

public interface IEcho : INeuron
{
    Task<int> Count();
}

public interface ISink : INeuron
{
    Task<string[]> Received();
}

[GrainType("test.echo")]
public sealed class Echo(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<CounterState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses)
    : Neuron<CounterState>(state, synapses), IEcho
{
    public Task<int> Count() => Task.FromResult(State.Count);

    protected override async IAsyncEnumerable<Signal> OnSignal(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (impulse.Signal is PingSignal ping)
        {
            await Store(new CounterState { Count = State.Count + 1, Seen = [.. State.Seen, ping.Text] });
            yield return new PongSignal($"pong:{ping.Text}");
        }
    }
}

[GrainType("test.sink")]
public sealed class Sink(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<CounterState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses)
    : Neuron<CounterState>(state, synapses), ISink
{
    public Task<string[]> Received() => Task.FromResult(State.Seen.ToArray());

    protected override async IAsyncEnumerable<Signal> OnSignal(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (impulse.Signal is PongSignal pong)
        {
            await Store(new CounterState { Count = State.Count + 1, Seen = [.. State.Seen, pong.Text] });
        }

        yield break;
    }
}

public sealed class OrleansBrainClusterTests
{
    private sealed class SiloConfig : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            _ = siloBuilder
                .AddMemoryGrainStorage(BrainStorage.Store)
                .UseDigitalBrainOrleans();
        }
    }

    private sealed class ClientConfig : IClientBuilderConfigurator
    {
        public void Configure(Microsoft.Extensions.Configuration.IConfiguration configuration, IClientBuilder clientBuilder)
        {
            _ = clientBuilder.AddMemoryStreams(BrainStorage.StreamProvider);
        }
    }

    [Fact]
    public async Task DecentralizedNeuronsPropagatePeerToPeerPersistSynapsesAndReinforceStdp()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new TestClusterBuilder(initialSilosCount: 2);
        builder.AddSiloBuilderConfigurator<SiloConfig>();
        builder.AddClientBuilderConfigurator<ClientConfig>();
        var cluster = builder.Build();
        await cluster.DeployAsync(ct);
        try
        {
            var brainId = new BrainId("halo-scale");
            var brain = new OrleansBrain(brainId, cluster.GrainFactory, cluster.Client);

            var echoId = new NeuronId(brainId, "test.echo", "a");
            var sinkId = new NeuronId(brainId, "test.sink", "b");

            var synapse = new SynapseEdge(
                new SynapseId("echo-to-sink"),
                Source: echoId,
                Target: sinkId,
                BaseWeight: 1.0f,
                IsPlastic: true,
                SignalType: nameof(PongSignal));

            var echo = cluster.GrainFactory.GetGrain<IEcho>(echoId.ToString());
            await echo.Connect(synapse, ct);

            var reply = await brain.AskAsync<PongSignal>(echoId, new PingSignal("hello"), ct);
            Assert.Equal("pong:hello", reply.Signal.Text);
            Assert.Equal(1, await echo.Count());

            // Give OneWay Fire a brief moment to land on Sink across silos
            var sink = cluster.GrainFactory.GetGrain<ISink>(sinkId.ToString());
            string[] received = [];
            for (var attempt = 0; attempt < 20; attempt++)
            {
                received = await sink.Received();
                if (received.Length > 0) { break; }
                await Task.Delay(50, ct);
            }

            Assert.Contains("pong:hello", received);

            // Reinforce STDP directly on Echo's persisted SynapseTable
            await echo.Reinforce(reply.Cause, Outcome.Success, ct);
            var synapses = await echo.Synapses();
            Assert.Single(synapses);
            Assert.True(synapses[0].PersonalDelta > 0f);
        }
        finally
        {
            await cluster.StopAllSilosAsync(ct);
        }
    }

    [Fact]
    public async Task OrleansBrainGraphConnectsRoutesLearnsAndDisconnectsOnCluster()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new TestClusterBuilder(initialSilosCount: 2);
        builder.AddSiloBuilderConfigurator<SiloConfig>();
        builder.AddClientBuilderConfigurator<ClientConfig>();
        var cluster = builder.Build();
        await cluster.DeployAsync(ct);
        try
        {
            var brainId = new BrainId("graph-brain");
            var brain = new OrleansBrain(brainId, cluster.GrainFactory, cluster.Client);
            var sinkId = new NeuronId(brainId, "test.sink", "s1");

            // Verify native GrainId round-trip without double-encoding type
            var grainId = sinkId.ToGrainId();
            Assert.Equal("test.sink", grainId.Type.ToString());
            Assert.Equal("graph-brain/s1", grainId.Key.ToString());
            Assert.True(NeuronId.TryFromGrainId(grainId, out var roundTripped));
            Assert.Equal(sinkId, roundTripped);

            var edge = new SynapseEdge(
                new SynapseId("in-to-sink"),
                Source: NeuronTarget.All,
                Target: sinkId,
                BaseWeight: 0.8f,
                IsPlastic: true,
                SignalType: nameof(PongSignal));

            await brain.ConnectAsync(edge, ct);
            var listed = await brain.GetSynapsesAsync(ct);
            Assert.Single(listed);

            var cause = await brain.SendAsync(new PongSignal("via-graph"), ct);
            var sink = cluster.GrainFactory.GetGrain<ISink>(sinkId.ToString());
            string[] received = [];
            for (var attempt = 0; attempt < 20; attempt++)
            {
                received = await sink.Received();
                if (received.Length > 0) { break; }
                await Task.Delay(50, ct);
            }

            Assert.Contains("via-graph", received);

            await brain.LearnAsync(cause, Outcome.Success, ct);
            var afterLearn = await brain.GetSynapsesAsync(ct);
            var updated = Assert.IsType<SynapseEdge>(Assert.Single(afterLearn));
            Assert.True(updated.PersonalDelta > 0f);

            await brain.DisconnectAsync(edge.Id, ct);
            Assert.Empty(await brain.GetSynapsesAsync(ct));
        }
        finally
        {
            await cluster.StopAllSilosAsync(ct);
        }
    }

    [Fact]
    public async Task BrainGraphGrainHardVetoesInhibitedTargetAndPersistsAcrossReactivation()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new TestClusterBuilder(initialSilosCount: 1);
        builder.AddSiloBuilderConfigurator<SiloConfig>();
        builder.AddClientBuilderConfigurator<ClientConfig>();
        var cluster = builder.Build();
        await cluster.DeployAsync(ct);
        try
        {
            var brainId = new BrainId("veto-brain");
            var sinkId = new NeuronId(brainId, "test.sink", "s-veto");
            var echoId = new NeuronId(brainId, "test.echo", "e-inhibitor");
            var graph = cluster.GrainFactory.GetGrain<IBrainGraph>(brainId.Value);

            var excitatory = new SynapseEdge(
                new SynapseId("exc-to-sink"),
                Source: NeuronTarget.All,
                Target: sinkId,
                BaseWeight: 0.8f,
                IsPlastic: true,
                SignalType: nameof(PongSignal));

            var inhibitory = new SynapseEdge(
                new SynapseId("inh-to-sink"),
                Source: echoId,
                Target: sinkId,
                BaseWeight: -1.0f,
                IsPlastic: false,
                SignalType: nameof(PongSignal));

            await graph.ConnectAsync(excitatory, ct);
            await graph.ConnectAsync(inhibitory, ct);

            var matchedBefore = await graph.MatchAndRecordAsync(
                CauseId.New(),
                nameof(PongSignal),
                typeof(PongSignal).FullName,
                ct);
            Assert.Empty(matchedBefore);

            var management = cluster.GrainFactory.GetGrain<IManagementGrain>(0);
            await management.ForceActivationCollection(TimeSpan.Zero, ct);

            var persisted = await graph.GetSynapsesAsync(ct);
            Assert.Equal(2, persisted.Length);

            var matchedAfter = await graph.MatchAndRecordAsync(
                CauseId.New(),
                nameof(PongSignal),
                typeof(PongSignal).FullName,
                ct);
            Assert.Empty(matchedAfter);
        }
        finally
        {
            await cluster.StopAllSilosAsync(ct);
        }
    }
}
