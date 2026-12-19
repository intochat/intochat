using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Kernel;
using DigitalBrain.Signals;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Kernel;

public sealed class DeclarativeReactsHybridFacts
{
    [Fact]
    public async Task DeclarativeReacts_ComponentManifestReactsAlsoWiresNeverActivatedNeuron()
    {
        ComponentManifests.Register(
            typeof(ManifestOnlyReactorNeuron),
            new ComponentManifest(new ComponentId("probe.os09.manifest-reactor"), Reacts: [typeof(TelemetryPing)]));

        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<ManifestOnlyReactorNeuron>();

        var brain = new BrainId("b-manifest-reacts");
        var sourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var reactorId = new NeuronId(brain, "probe.os09.manifest-reactor", "default");
        Assert.False(os.IsActive(reactorId));

        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            await os.Get<IPingSource>(sourceId).Emit(11, "via-manifest");
            await os.Idle();
            Assert.True(os.IsActive(reactorId));
            var received = await os.Get<IPingReactor>(reactorId).Received();
            Assert.Equal([11], received);
        }
    }

    [Fact]
    public async Task DeclarativeReacts_WithImperativeEnsureBrainWideForOtherSignal_ReceivesOtherFromAnySourceWhileFilteringDeclarative()
    {
        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<ExtraSourceNeuron>();
        os.Register<HybridReactsAndImperativeNeuron>();

        var brain = new BrainId("b-reacts-imperative-other");
        var pingSourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var extraSourceId = new NeuronId(brain, "probe.os09.extra-source", "e1");
        var reactorId = new NeuronId(brain, "probe.os09.hybrid-reactor", "default");

        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            var reactor = os.Get<IHybridReactor>(reactorId);
            await reactor.SubscribeExtraBrainWide();
            await EmitHybridWaveAsync(os, reactor, extraSourceId, pingSourceId, 10, 99, 1, "allowed", [10], [1]);
            await os.Restart();
            await EmitHybridWaveAsync(os, reactor, extraSourceId, pingSourceId, 20, 88, 2, "allowed-after-restart", [10, 20], [1, 2]);
        }
    }

    private static async Task EmitHybridWaveAsync(
        TestOS os, IHybridReactor reactor, NeuronId extraSourceId, NeuronId pingSourceId,
        int extra, int pingIgnored, int pingAllowed, string note, int[] expectedExtras, int[] expectedPings)
    {
        await os.Get<IExtraSource>(extraSourceId).EmitExtra(extra);
        await os.Get<IExtraSource>(extraSourceId).EmitPing(pingIgnored);
        await os.Get<IPingSource>(pingSourceId).Emit(pingAllowed, note);
        await os.Idle();
        Assert.Equal(expectedExtras, await reactor.ReceivedExtras());
        Assert.Equal(expectedPings, await reactor.ReceivedPings());
    }

    [Fact]
    public async Task DeclarativeReacts_WithImperativeEnsureBrainWideForSameSignal_ReceivesFromAnySource()
    {
        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<ExtraSourceNeuron>();
        os.Register<HybridReactsAndImperativeNeuron>();

        var brain = new BrainId("b-reacts-imperative-same");
        var pingSourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var extraSourceId = new NeuronId(brain, "probe.os09.extra-source", "e1");
        var reactorId = new NeuronId(brain, "probe.os09.hybrid-reactor", "default");

        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            var reactor = os.Get<IHybridReactor>(reactorId);
            await reactor.SubscribePingBrainWide();
            await os.Get<IExtraSource>(extraSourceId).EmitPing(77);
            await os.Get<IPingSource>(pingSourceId).Emit(78, "matching");
            await os.Idle();
            var pings = await reactor.ReceivedPings();
            Assert.Equal([77, 78], pings);
        }
    }

    [Fact]
    public async Task DeclarativeReacts_DueAndReconcile_IncludesSubscriberWithPersistedPointToPointFollow()
    {
        AssertDueWithPointToPointAndBrainWide();

        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<ExtraSourceNeuron>();
        os.Register<HybridReactsAndImperativeNeuron>();

        var osBrain = new BrainId("b-reacts-reconcile-e2e");
        var osPingSourceId = new NeuronId(osBrain, "probe.os09.source", "s1");
        var osExtraSourceId = new NeuronId(osBrain, "probe.os09.extra-source", "e1");
        var osReactorId = new NeuronId(osBrain, "probe.os09.hybrid-reactor", "default");

        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(osBrain)))
        {
            await AssertReconcileFollowsAfterRestartAsync(os, osPingSourceId, osExtraSourceId, osReactorId);
        }
    }

    private static async Task AssertReconcileFollowsAfterRestartAsync(TestOS os, NeuronId osPingSourceId, NeuronId osExtraSourceId, NeuronId osReactorId)
    {
        var reactor = os.Get<IHybridReactor>(osReactorId);
        await reactor.FollowExtraFrom(osExtraSourceId);
        await reactor.DropBrainWide();
        await os.Idle();

        os.FailNextPublishAfterAppend(osPingSourceId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => os.Get<IPingSource>(osPingSourceId).Emit(55, "reconcile-me"));
        await os.Idle();
        Assert.Empty(await reactor.ReceivedPings());

        await os.Restart();
        Assert.Equal<int[]>([55], await os.Get<IHybridReactor>(osReactorId).ReceivedPings());
    }

    private static void AssertDueWithPointToPointAndBrainWide()
    {
        var brain = new BrainId("b-reacts-due-direct");
        var sourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var extraSourceId = new NeuronId(brain, "probe.os09.extra-source", "e1");
        var reactorId = new NeuronId(brain, "probe.os09.hybrid-reactor", "default");

        var index = new DeclarativeReactsIndex();
        index.Register("probe.os09.hybrid-reactor", typeof(HybridReactsAndImperativeNeuron));

        var subscriptions = new SubscriptionIndex();
        var pointToPointOnly = Subscriptions.None(reactorId)
            .Add(extraSourceId, [SignalAliases.Of(typeof(TelemetryExtra))], new Position(1), DateTimeOffset.UtcNow);
        subscriptions.Fold(pointToPointOnly);

        var pingAlias = SignalAliases.Of(typeof(TelemetryPing));
        var stubView = new StubJournalView(subscriptions, [new AliasMark(sourceId, pingAlias, new Position(2))]);
        Assert.Equal([reactorId], index.Due(brain, stubView, ClassOf, SignalOf));

        subscriptions.Fold(pointToPointOnly.AddBrainWide([pingAlias], new Position(2), DateTimeOffset.UtcNow));
        Assert.Empty(index.Due(brain, stubView, ClassOf, SignalOf));
    }

    private static Type? ClassOf(string type) => type switch
    {
        "probe.os09.source" => typeof(PingSourceNeuron),
        "probe.os09.extra-source" => typeof(ExtraSourceNeuron),
        "probe.os09.hybrid-reactor" => typeof(HybridReactsAndImperativeNeuron),
        _ => null,
    };

    private static Type? SignalOf(string alias) => alias switch
    {
        "probe.telemetry.ping" => typeof(TelemetryPing),
        "probe.telemetry.extra" => typeof(TelemetryExtra),
        _ => null,
    };
}
