using System.Runtime.CompilerServices;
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
        await host.Brain.ConnectAsync(new Synapse("s1", NeuronTarget.All, NeuronTarget.Of(n1.Id), 0.9f, signalType: SignalTypes.Of<PingSignal>()), ct);
        await host.Brain.ConnectAsync(new Synapse("s2", NeuronTarget.All, NeuronTarget.Of(n2.Id), 0.6f, signalType: SignalTypes.Of<PingSignal>()), ct);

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
        var targetId = new NeuronId(host.Brain.Id, "target", "main");
        var target = new DelegateNeuron(targetId, _ => [new PongSignal("fired")], threshold: 0.6f);

        await host.Brain.MountAsync(target, ct);
        await host.Brain.ConnectAsync(new Synapse("w1", NeuronTarget.All, NeuronTarget.Of(targetId), 0.4f), ct);

        var singleWave = await host.StimulateAndRecordAsync(new PingSignal("one"), ct: ct);
        target.AssertNotActivated();
        Assert.DoesNotContain(singleWave, static e => e.Payload is PongSignal);

        await host.Brain.ConnectAsync(new Synapse("w2", NeuronTarget.All, NeuronTarget.Of(targetId), 0.4f), ct);
        var combinedWave = await host.StimulateAndRecordAsync(new PingSignal("two"), ct: ct);

        var pong = combinedWave.AssertFired<PongSignal>();
        Assert.Equal("fired", pong.From);
    }

    [Fact]
    public async Task SelfLoopRoutesAreExcludedAcrossExactTypeAndGeneralBuckets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("no-self-loop-brain");
        var emitterId = new NeuronId(host.Brain.Id, "peer", "p1");
        var peerId = new NeuronId(host.Brain.Id, "peer", "p2");
        var emitter = new DelegateNeuron(
            emitterId,
            env => env.Payload is PingSignal { Label: "start" } ? [new PingSignal("hop")] : [new PongSignal("self-loop")]);
        var peer = new DelegateNeuron(peerId, _ => [new PongSignal("peer")]);

        var pingType = SignalTypes.Of<PingSignal>();
        await host.Brain.MountAsync(emitter, ct);
        await host.Brain.MountAsync(peer, ct);
        await host.Brain.ConnectAsync(new Synapse("entry", NeuronTarget.All, NeuronTarget.Of(emitterId), 0.9f, signalType: pingType), ct);
        await host.Brain.ConnectAsync(new Synapse("self-exact", NeuronTarget.Of(emitterId), NeuronTarget.Of(emitterId), 0.9f, signalType: pingType), ct);
        await host.Brain.ConnectAsync(new Synapse("self-type", NeuronTarget.OfType("peer"), NeuronTarget.OfType("peer"), 0.9f, signalType: pingType), ct);
        await host.Brain.ConnectAsync(new Synapse("self-all", NeuronTarget.All, NeuronTarget.Of(emitterId), 0.9f, signalType: pingType), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("start"), ct: ct);

        Assert.Equal(1, emitter.ActivationCount);
        Assert.Equal(1, peer.ActivationCount);
        Assert.DoesNotContain(wave.Select(static e => e.Payload).OfType<PongSignal>(), static p => p.From == "self-loop");
    }

    [Fact]
    public async Task ExcitatoryStimulusBecomesPrimaryEvenWhenInhibitorySynapseEvaluatesFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("primary-selection-brain");
        var targetId = new NeuronId(host.Brain.Id, "target", "main");
        var target = new DelegateNeuron(targetId, (_, _) => new Signal[] { new PongSignal("fired") }.ToAsyncEnumerable(), threshold: 0.25f);

        await host.Brain.MountAsync(target, ct);
        await host.Brain.ConnectAsync(new Synapse("inhib", NeuronTarget.All, NeuronTarget.Of(targetId), -0.3f, signalType: SignalTypes.Of<PongSignal>()), ct);
        await host.Brain.ConnectAsync(new Synapse("excite", NeuronTarget.All, NeuronTarget.Of(targetId), 0.8f, signalType: SignalTypes.Of<PingSignal>()), ct);

        var onlyInhib = await host.StimulateAndRecordAsync(new PongSignal("only-inhib"), ct: ct);
        target.AssertNotActivated();
        _ = Assert.Single(onlyInhib);

        var wave = await host.StimulateAndRecordAsync([new PongSignal("inhib"), new PingSignal("excite")], ct: ct);
        Assert.Equal(1, target.ActivationCount);
        Assert.Equal(3, wave.Count);
        Assert.Equal(wave[1].Id, wave[2].ParentId);
    }

    private static DelegateNeuron CreateBarrierNeuron(
        BrainId brainId,
        string key,
        TaskCompletionSource ownEntered,
        TaskCompletionSource peerEntered)
    {
        var id = new NeuronId(brainId, "worker", key);
        return new DelegateNeuron(id, (_, ct) => ReactWithBarrierAsync(key, ownEntered, peerEntered, ct));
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
