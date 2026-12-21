using System.Runtime.CompilerServices;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed record PingSignal(string Label) : Signal;

public sealed record PongSignal(string From) : Signal;

public sealed class WavePropagationAndConcurrencyFacts
{
    [Fact]
    public async Task MultiNeuronFrontierExecutesConcurrentlyWithDeterministicOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("concurrent-brain");
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var n1 = CreateBarrierNeuron(host.Brain.Id, "n1", firstEntered, secondEntered);
        var n2 = CreateBarrierNeuron(host.Brain.Id, "n2", secondEntered, firstEntered);

        await host.Brain.MountAsync(n1, ct);
        await host.Brain.MountAsync(n2, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s1"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(n1.Id), 0.9f, SignalSpecifications.OfType<PingSignal>()), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s2"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(n2.Id), 0.6f, SignalSpecifications.OfType<PingSignal>()), ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        var wave = await host.StimulateAndRecordAsync(new PingSignal("go"), ct: cts.Token);
        var pongs = wave.Select(static e => e.Payload).OfType<PongSignal>().Select(static p => p.From).ToArray();

        Assert.Equal(["n1", "n2"], pongs);
    }

    [Fact]
    public async Task DendriticCoincidenceRequiresCombinedCurrentToCrossThreshold()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("coincidence-brain");
        var targetId = new NeuronId(host.Brain.Id, new NeuronType("target"), new NeuronKey("main"));
        var target = new DelegateNeuron(targetId, _ => [new PongSignal("fired")], threshold: new ActivationThreshold(0.6f));

        await host.Brain.MountAsync(target, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("w1"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.4f), ct);

        var singleWave = await host.StimulateAndRecordAsync(new PingSignal("one"), ct: ct);
        WaveAssertions.AssertNotActivated(target);
        Assert.DoesNotContain(singleWave, static e => e.Payload is PongSignal);

        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("w2"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.4f), ct);
        var combinedWave = await host.StimulateAndRecordAsync(new PingSignal("two"), ct: ct);

        var pong = WaveAssertions.AssertFired<PongSignal>(combinedWave);
        Assert.Equal("fired", pong.From);
    }

    private static DelegateNeuron CreateBarrierNeuron(
        BrainId brainId,
        string key,
        TaskCompletionSource ownEntered,
        TaskCompletionSource peerEntered)
    {
        var id = new NeuronId(brainId, new NeuronType("worker"), new NeuronKey(key));
        return new DelegateNeuron(id, (stimuli, ct) => ReactWithBarrierAsync(key, ownEntered, peerEntered, ct));
    }

    private static async IAsyncEnumerable<Signal> ReactWithBarrierAsync(
        string key,
        TaskCompletionSource ownEntered,
        TaskCompletionSource peerEntered,
        [EnumeratorCancellation] CancellationToken ct)
    {
        _ = ownEntered.TrySetResult();
        await peerEntered.Task.WaitAsync(ct);
        yield return new PongSignal(key);
    }
}
