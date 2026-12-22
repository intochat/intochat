using DigitalBrain;
using IntoChat.OS.Contracts;
using DigitalBrain.Engine;
using IntoChat.OS.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Testing;

namespace IntoChat.OS.Tests.Unit;

public sealed class ModernTestOSArchitectureFacts
{
    [NeuronAlias("test.counter")]
    public interface ITestCounter
    {
        Task<int> IncrementAsync(int delta);
        Task<int> ReadAsync();
    }

    public sealed record CounterState(int Total)
    {
        public CounterState() : this(0) { }
    }

    public sealed record CounterIncrementedSignal(int Total) : Signal;

    [Neuron("test.counter")]
    public sealed class TestCounterNeuron : Neuron<CounterState>, ITestCounter
    {
        public async Task<int> IncrementAsync(int delta)
        {
            var next = State.Total + delta;
            await Save(new CounterState(next), [new CounterIncrementedSignal(next)]);
            return next;
        }

        public Task<int> ReadAsync() => Task.FromResult(State.Total);
    }

    public sealed record PingSignal(string Message) : Signal;
    public sealed record PongSignal(string Reply) : Signal;

    [Fact]
    public async Task TestOSRunsRealNeuronsInProcessViaClientProxy()
    {
        await using var os = TestOS.Local().Register<TestCounterNeuron>();

        var counter = os.Brain.Get<ITestCounter>("main");
        Assert.Equal(5, await counter.IncrementAsync(5));
        Assert.Equal(8, await counter.IncrementAsync(3));
        Assert.Equal(8, await counter.ReadAsync());
    }

    [Fact]
    public async Task TestOSSupportsRealDigitalBrainEngineWavesAndLearning()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = TestOS.Local();

        var responderId = new NeuronId(os.Brain.Id, "test.responder", "main");
        var responder = new DelegateNeuron(responderId, static (signals, _) =>
        {
            var ping = signals.ToArray().OfType<PingSignal>().First();
            return ValueTask.FromResult<IReadOnlyList<Signal>>([new PongSignal($"pong:{ping.Message}")]);
        });

        await os.Brain.MountAsync(responder, ct);
        var synapseId = new SynapseId("ping-to-responder");
        await os.ConnectAsync(
            WeightedSynapse.For<PingSignal>(
                synapseId,
                NeuronTarget.All,
                new NeuronTarget(responderId.Type, responderId.Key),
                baseWeight: 0.5f,
                isPlastic: true),
            ct);

        var wave = await os.PropagateAndRecordAsync(new PingSignal("hello"), ct);
        var pong = wave.AssertEmitted<PongSignal>();
        Assert.Equal("pong:hello", pong.Reply);

        var causeId = wave[0].Cause;
        await os.LearnAsync(causeId, new Outcome(1.0f), ct);
        await os.EngineBrain.AssertPersonalDeltaPositiveAsync(synapseId, ct);
    }

    [Fact]
    public async Task TestOSStreamsReactiveSignalsViaBrainOn()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = TestOS.Local().Register<TestCounterNeuron>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        var received = new TaskCompletionSource<CounterIncrementedSignal>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Run(async () =>
        {
            await foreach (var impulse in os.Brain.On<CounterIncrementedSignal>(cts.Token))
            {
                _ = received.TrySetResult(impulse.Signal);
                break;
            }
        }, cts.Token);

        await Task.Delay(25, cts.Token);
        var counter = os.Brain.Get<ITestCounter>("stream-test");
        _ = await counter.IncrementAsync(42);

        var signal = await received.Task.WaitAsync(TimeSpan.FromSeconds(3), ct);
        Assert.Equal(42, signal.Total);
        await reader;
    }
}
