using System.Runtime.CompilerServices;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Runtime.Orleans.Topology;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class OrleansBrainClusterTests(OrleansClusterFixture fixture)
{
    private OrleansBrainFactory Factory => fixture.SiloServices.GetRequiredService<OrleansBrainFactory>();

    [Fact]
    public async Task AskAsyncMultiHopPropagationIsPureAndDrainsDownstreamHops()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-hop-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        _ = Assert.IsType<OrleansBrain>(brain);
        var sensorId = new NeuronId(brainId, "sensor", "s1");
        var motorId = new NeuronId(brainId, "motor", "m1");
        var auditId = new NeuronId(brainId, "audit", "a1");
        var auditCount = 0;

        await brain.MountAsync(new RelayNeuron(sensorId, static s => new IntegrationMidSignal($"{((IntegrationAskSignal)s).Text}->mid")), ct);
        await brain.MountAsync(new RelayNeuron(motorId, static s => new IntegrationReplySignal($"{((IntegrationMidSignal)s).Text}->reply")), ct);
        await brain.MountAsync(new ActionNeuron(auditId, () => Interlocked.Increment(ref auditCount)), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(new SynapseId("ext-sensor"), NeuronTarget.All, sensorId, 0.9f), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationMidSignal>(new SynapseId("sensor-motor"), sensorId, motorId, 0.9f), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationReplySignal>(new SynapseId("motor-audit"), motorId, auditId, 0.9f), ct);

        var reply1 = await brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("ping"), ct);
        var reply2 = await brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("ping"), ct);
        Assert.Equal(reply1, reply2);
        Assert.Equal("ping->mid->reply", reply1.Signal.Text);
        Assert.Equal(2, Volatile.Read(ref auditCount));
    }

    [Fact]
    public async Task BlockSynapseBlocksTargetNeuron()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-veto-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var importedId = new NeuronId(brainId, "imported", "m1");
        var fired = false;

        await brain.MountAsync(new ActionNeuron(importedId, () => fired = true), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(new SynapseId("ext-imp"), NeuronTarget.All, importedId, 0.9f), ct);
        await brain.ConnectAsync(new IntegrationBlockSynapse(new SynapseId("owner-veto"), NeuronTarget.All, importedId, SignalName.Of<IntegrationAskSignal>()), ct);

        _ = await brain.SendAsync(new IntegrationAskSignal("blocked"), ct);
        Assert.False(fired);
    }

    [Fact]
    public async Task OnStreamFiltersBySourceAndDeliversBrainWide()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-stream-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var repoA = new NeuronId(brainId, "repo", "a");
        var repoB = new NeuronId(brainId, "repo", "b");

        await brain.MountAsync(new RelayNeuron(repoA, static _ => new IntegrationNoteSignal("from-a")), ct);
        await brain.MountAsync(new RelayNeuron(repoB, static _ => new IntegrationNoteSignal("from-b")), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(new SynapseId("s-a"), NeuronTarget.All, repoA, 0.9f), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(new SynapseId("s-b"), NeuronTarget.All, repoB, 0.9f), ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var scopedTask = ReadCountAsync(brain.On<IntegrationNoteSignal>(repoA, cts.Token), 1, cts.Token);
        var allTask = ReadCountAsync(brain.On<IntegrationNoteSignal>(cts.Token), 2, cts.Token);
        await Task.Delay(100, cts.Token);

        _ = await brain.SendAsync(new IntegrationAskSignal("go"), cts.Token);
        var scoped = await scopedTask;
        var all = await allTask;

        var scopedItem = Assert.Single(scoped);
        Assert.Equal("from-a", scopedItem.Signal.Text);
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public async Task LearnAsyncPersistsAcrossBrainGraphGrainDeactivationAndReactivation()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-persist-{Guid.NewGuid():N}");
        var motorId = new NeuronId(brainId, "motor", "m1");
        var synapseId = new SynapseId("plastic-1");
        float expectedDelta;

        await using (var brain1 = Factory.CreateBrain(brainId))
        {
            await brain1.MountAsync(new RelayNeuron(motorId, static s => new IntegrationReplySignal($"ok:{((IntegrationAskSignal)s).Text}")), ct);
            await brain1.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(synapseId, NeuronTarget.All, motorId, 0.5f, isPlastic: true), ct);
            var reply = await brain1.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("go"), ct);
            await brain1.LearnAsync(reply.Cause, Outcome.Success, ct);
            var learned = Assert.IsType<WeightedSynapse>(Assert.Single(await brain1.GetSynapsesAsync(ct), s => s.Id == synapseId));
            Assert.True(learned.PersonalDelta > 0f);
            expectedDelta = learned.PersonalDelta;
        }

        await fixture.SiloServices.GetRequiredService<IGrainFactory>().GetGrain<IBrainGraphGrain>(brainId.Value).DeactivateNowAsync();
        await using var brain2 = await Factory.OpenBrainAsync(brainId, ct: ct);
        var reloaded = Assert.IsType<WeightedSynapse>(Assert.Single(await brain2.GetSynapsesAsync(ct), s => s.Id == synapseId));
        Assert.Equal(expectedDelta, reloaded.PersonalDelta);
        var replyAfter = await brain2.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("after-open"), ct);
        Assert.Equal("ok:after-open", replyAfter.Signal.Text);
    }

    [Fact]
    public async Task LearnAsyncPositiveAndNegativeOutcomesAdjustPlasticSynapseWeight()
    {
        var ct = TestContext.Current.CancellationToken;
        var positiveDelta = await RunSingleLearningStepAsync(Outcome.Success, ct);
        var negativeDelta = await RunSingleLearningStepAsync(Outcome.Failure, ct);

        Assert.True(positiveDelta > 0f, $"Expected positive PersonalDelta, got {positiveDelta}.");
        Assert.True(negativeDelta < 0f, $"Expected negative PersonalDelta, got {negativeDelta}.");
    }

    [Fact]
    public async Task DisposingOneBrainDoesNotUnmountNeuronsInAnotherBrain()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainIdA = new BrainId($"brain-iso-a-{Guid.NewGuid():N}");
        var brainIdB = new BrainId($"brain-iso-b-{Guid.NewGuid():N}");
        var brainA = Factory.CreateBrain(brainIdA);
        await using var brainB = Factory.CreateBrain(brainIdB);

        var neuronB = new NeuronId(brainIdB, "motor", "b1");
        await brainB.MountAsync(new RelayNeuron(neuronB, static s => new IntegrationReplySignal($"b:{((IntegrationAskSignal)s).Text}")), ct);
        await brainB.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(new SynapseId("s-b"), NeuronTarget.All, neuronB, 0.9f), ct);

        await brainA.DisposeAsync();
        var reply = await brainB.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("alive"), ct);
        Assert.Equal("b:alive", reply.Signal.Text);
    }

    [Fact]
    public async Task FactoryNeuronConstructsOnceAndUnmountInvokesOnDeactivatedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-factory-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var neuronId = new NeuronId(brainId, "counted", "u1");
        var counter = fixture.SiloServices.GetRequiredService<FactoryConstructionCounter>();
        var runtime = fixture.SiloServices.GetRequiredService<INeuronRuntime>();

        await brain.MountAsync(new CountedFactoryNeuron(neuronId), ct);
        Assert.Equal(1, counter.GetCount(neuronId));
        Assert.Equal(0, counter.GetDeactivationCount(neuronId));

        var grain = fixture.SiloServices.GetRequiredService<IGrainFactory>().GetGrain<INeuronActivationGrain>(neuronId.ToString());
        var codec = fixture.SiloServices.GetRequiredService<OrleansJsonCodec>();
        _ = await grain.ExecuteAsync([codec.EncodeSignal(new IntegrationAskSignal("hi"))], ct);
        Assert.Equal(1, counter.GetCount(neuronId));

        Assert.True(await runtime.UnmountAsync(neuronId, ct));
        Assert.Equal(1, counter.GetDeactivationCount(neuronId));
        Assert.False(await runtime.UnmountAsync(neuronId, ct));
    }

    [Fact]
    public void SiloServicesRegistersBrainOptionsViaIOptions()
    {
        var options = fixture.SiloServices.GetRequiredService<IOptions<BrainOptions>>().Value;
        options.Validate();
        Assert.Equal(0.35f, options.DefaultThreshold);
    }

    [Fact]
    public async Task ExecuteAsyncWhenCancelledCancelsGrainTurnPromptly()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-cancel-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var slowId = new NeuronId(brainId, "slow", "s1");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await brain.MountAsync(new SlowNeuron(slowId, started, cancelled), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(new SynapseId("ext-slow"), NeuronTarget.All, slowId, 0.9f), ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var askTask = brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("wait"), cts.Token).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        cts.Cancel();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => askTask);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    private async Task<float> RunSingleLearningStepAsync(Outcome outcome, CancellationToken ct)
    {
        var brainId = new BrainId($"brain-learn-opt-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var neuronId = new NeuronId(brainId, "motor", "m1");
        var synapseId = new SynapseId("syn-1");

        await brain.MountAsync(new RelayNeuron(neuronId, static s => new IntegrationReplySignal(((IntegrationAskSignal)s).Text)), ct);
        await brain.ConnectAsync(WeightedSynapse.For<IntegrationAskSignal>(synapseId, NeuronTarget.All, neuronId, 0.5f, isPlastic: true), ct);

        var cause = await brain.SendAsync(new IntegrationAskSignal("go"), ct);
        await brain.LearnAsync(cause, outcome, ct);

        var synapse = Assert.IsType<WeightedSynapse>(Assert.Single(await brain.GetSynapsesAsync(ct), s => s.Id == synapseId));
        return synapse.PersonalDelta;
    }

    private static async Task<List<Impulse<TSignal>>> ReadCountAsync<TSignal>(
        IAsyncEnumerable<Impulse<TSignal>> stream,
        int count,
        CancellationToken ct) where TSignal : Signal
    {
        var list = new List<Impulse<TSignal>>(count);
        await foreach (var item in stream.WithCancellation(ct))
        {
            list.Add(item);
            if (list.Count >= count) { break; }
        }

        return list;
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

    private sealed class ActionNeuron(NeuronId id, Action onFire) : INeuron
    {
        public NeuronId Id => id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            onFire();
            yield break;
        }
    }

    private sealed class SlowNeuron(NeuronId id, TaskCompletionSource started, TaskCompletionSource cancelled) : INeuron
    {
        public NeuronId Id => id;

        public async IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, [EnumeratorCancellation] CancellationToken ct = default)
        {
            _ = started.TrySetResult();
            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); }
            catch (OperationCanceledException) { _ = cancelled.TrySetResult(); throw; }
            yield break;
        }
    }
}
