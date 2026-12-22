using DigitalBrain.Engine;
using DigitalBrain.Engine.Knowledge;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed class FrameworkEndToEndFacts
{
    private sealed record QuerySignal(string Text, bool Allowed) : Signal;
    private sealed record HopSignal(string Text) : Signal;
    private sealed record FinalAnswerSignal(string Answer) : Signal;

    private sealed class PolicyGateSynapse(SynapseId id, NeuronTarget target) : IResonanceSynapse
    {
        public SynapseId Id { get; } = id;
        public NeuronTarget Source => NeuronTarget.All;
        public NeuronTarget Target { get; } = target;

        public ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context)
            => context.Impulse.Signal is QuerySignal q
                ? (q.Allowed ? ResonanceSynapseEffect.Conduct(0.95f) : ResonanceSynapseEffect.Block)
                : ResonanceSynapseEffect.None;
    }

    [Fact]
    public async Task EndToEndBrainCombinesCustomGateStreamObservationCausalStdpAndKnowledgeMerge()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("e2e-brain", CreateOptions());
        var (nA, nB, nC, nD) = await WireEndToEndBrainAsync(host.Brain, ct);

        var blockedWave = await host.PropagateAndRecordAsync(new QuerySignal("denied", Allowed: false), ct);
        _ = Assert.Single(blockedWave);
        nA.AssertNotActivated();

        using var subCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var observedTask = ObserveFirstAsync(host.Brain.On<FinalAnswerSignal>(nD, subCts.Token));
        var firstReply = await host.Brain.AskAsync<FinalAnswerSignal>(new QuerySignal("hello", Allowed: true), ct);
        Assert.Equal(firstReply.Signal, (await observedTask.WaitAsync(TimeSpan.FromSeconds(5), ct)).Signal);
        subCts.Cancel();
        Assert.Equal("ok:hello", firstReply.Signal.Answer);
        Assert.Equal(4, nA.ActivationCount + nB.ActivationCount + nC.ActivationCount + nD.ActivationCount);

        for (var i = 0; i < 6; i++) { await host.Brain.LearnAsync(firstReply.Cause, Outcome.Success, ct); }

        var before = (nA.ActivationCount, nB.ActivationCount, nC.ActivationCount, nD.ActivationCount);
        var fastReply = await host.Brain.AskAsync<FinalAnswerSignal>(new QuerySignal("fast", Allowed: true), ct);
        Assert.Equal("ok:fast", fastReply.Signal.Answer);
        Assert.Equal((1, 0, 0, 1), (nA.ActivationCount - before.Item1, nB.ActivationCount - before.Item2, nC.ActivationCount - before.Item3, nD.ActivationCount - before.Item4));
        await VerifyKnowledgeMergePreservesPersonalDeltaAsync(host.Brain, [nA.Id, nB.Id, nC.Id, nD.Id], ct);
    }

    private static BrainOptions CreateOptions() => new()
    {
        DefaultThreshold = 0.35f,
        Learning = new LearningOptions
        {
            EnableCausalShortcuts = true,
            Rate = 0.15f,
            ShortcutThreshold = 0.35f,
            ShortcutGain = 4f,
            DetourDecayMultiplier = 2f,
            HopDecay = 0.9f,
        },
    };

    private static async ValueTask<(DelegateNeuron A, DelegateNeuron B, DelegateNeuron C, DelegateNeuron D)> WireEndToEndBrainAsync(
        Brain brain,
        CancellationToken ct)
    {
        var nA = new DelegateNeuron(new NeuronId(brain.Id, "stage", "a"), static s => s is QuerySignal q ? [new HopSignal(q.Text)] : []);
        var nB = new DelegateNeuron(new NeuronId(brain.Id, "stage", "b"), static s => s is HopSignal h ? [new HopSignal(h.Text)] : []);
        var nC = new DelegateNeuron(new NeuronId(brain.Id, "stage", "c"), static s => s is HopSignal h ? [new HopSignal(h.Text)] : []);
        var nD = new DelegateNeuron(new NeuronId(brain.Id, "stage", "d"), static s => s is HopSignal h ? [new FinalAnswerSignal($"ok:{h.Text}")] : []);

        await brain.MountAsync(nA, ct);
        await brain.MountAsync(nB, ct);
        await brain.MountAsync(nC, ct);
        await brain.MountAsync(nD, ct);

        await brain.ConnectAsync(new PolicyGateSynapse(new SynapseId("gate:in"), nA.Id), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e2e:ab"), nA.Id, nB.Id, 0.85f, isPlastic: true, knowledge: new KnowledgeId("k:v1")), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e2e:bc"), nB.Id, nC.Id, 0.85f, isPlastic: true, knowledge: new KnowledgeId("k:v1")), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e2e:cd"), nC.Id, nD.Id, 0.85f, isPlastic: true, knowledge: new KnowledgeId("k:v1")), ct);
        return (nA, nB, nC, nD);
    }

    private static async ValueTask VerifyKnowledgeMergePreservesPersonalDeltaAsync(
        Brain brain,
        NeuronId[] mounted,
        CancellationToken ct)
    {
        var current = await brain.GetSynapsesAsync(ct);
        var currentCd = current.OfType<WeightedSynapse>().Single(static s => s.Id == new SynapseId("e2e:cd"));
        var incoming = new WeightedSynapse(currentCd.Id, currentCd.Source, currentCd.Target, 0.88f, 0f, isPlastic: true, knowledge: new KnowledgeId("k:v2"));

        var report = KnowledgeMerger.Merge(current, [incoming], mounted.ToHashSet(), conflictThreshold: 0.5f);
        var rebased = Assert.Single(report.Rebased);
        Assert.Equal(new KnowledgeId("k:v2"), rebased.Knowledge);
        Assert.Equal(0.88f, rebased.BaseWeight, 4);
        Assert.Equal(currentCd.PersonalDelta, rebased.PersonalDelta, 4);
    }

    private static async Task<Impulse<FinalAnswerSignal>> ObserveFirstAsync(IAsyncEnumerable<Impulse<FinalAnswerSignal>> stream)
    {
        await foreach (var item in stream)
        {
            return item;
        }

        throw new InvalidOperationException("Stream ended without emitting.");
    }
}
