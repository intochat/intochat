using static IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining.BrainTrainingMcpHarness;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining;

public sealed class BrainCausalStdpScenariosFacts
{
    [Fact]
    public async Task T15_ThreeHopHomogeneousChainSynthesizesDirectStdpShortcut()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t15");
        await using var client = await ConnectAsync(ct);

        await SetupThreeHopChainAsync(client, brainId, ct);

        var prop = await PropagateAsync(client, brainId, "entry", "ch15", "stdp-3hop", ct: ct);
        var causeId = prop.Impulses.First(static i => i.SignalType == "BrainReplySignal").CauseId;
        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);

        Assert.Contains(learned.Synapses, static s =>
            s.Id.StartsWith("stdp:", StringComparison.Ordinal)
            && s.Source.Contains("r1", StringComparison.Ordinal)
            && s.Target.Contains("s1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T16_RepeatedReinforcementStrengthensStdpShortcutAndDecaysDetour()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t16");
        await using var client = await ConnectAsync(ct);

        await SetupThreeHopChainAsync(client, brainId, ct);

        var firstProp = await PropagateAsync(client, brainId, "entry", "ch16", "iter-0", ct: ct);
        var firstCause = firstProp.Impulses.First(static i => i.SignalType == "BrainReplySignal").CauseId;
        var firstLearn = await LearnAsync(client, brainId, firstCause, 1.0f, ct);
        var initialShortcut = Assert.Single(firstLearn.Synapses, static s => s.Id.StartsWith("stdp:", StringComparison.Ordinal));
        var initialDetour = Assert.Single(firstLearn.Synapses, static s => s.Id == "r1-r2");

        var lastLearn = firstLearn;
        for (var i = 1; i <= 5; i++)
        {
            var prop = await PropagateAsync(client, brainId, "entry", "ch16", $"iter-{i}", ct: ct);
            var cause = prop.Impulses.First(static imp => imp.SignalType == "BrainReplySignal").CauseId;
            lastLearn = await LearnAsync(client, brainId, cause, 1.0f, ct);
        }

        var finalShortcut = Assert.Single(lastLearn.Synapses, static s => s.Id.StartsWith("stdp:", StringComparison.Ordinal));
        var finalDetour = Assert.Single(lastLearn.Synapses, static s => s.Id == "r1-r2");
        Assert.True(finalShortcut.EffectiveWeight > initialShortcut.EffectiveWeight,
            $"Expected shortcut weight to grow ({initialShortcut.EffectiveWeight} -> {finalShortcut.EffectiveWeight}).");
        Assert.True(finalDetour.EffectiveWeight < initialDetour.EffectiveWeight,
            $"Expected detour weight to decay ({initialDetour.EffectiveWeight} -> {finalDetour.EffectiveWeight}).");
    }

    [Fact]
    public async Task T17_FourHopRelayChainCollapsesIntermediateHopsViaStdp()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t17");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Relay, "r2", ct);
        _ = await MountAsync(client, brainId, Relay, "r3", ct);
        _ = await MountAsync(client, brainId, Sink, "s1", ct);

        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", signalType: "entry", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r1-r2", Relay, "r1", Relay, "r2", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r2-r3", Relay, "r2", Relay, "r3", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r3-s1", Relay, "r3", Sink, "s1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);

        for (var i = 0; i < 3; i++)
        {
            var prop = await PropagateAsync(client, brainId, "entry", "ch17", $"4hop-{i}", ct: ct);
            var cause = prop.Impulses.First(static imp => imp.SignalType == "BrainReplySignal").CauseId;
            _ = await LearnAsync(client, brainId, cause, 1.0f, ct);
        }

        var synapses = await GetSynapsesAsync(client, brainId, ct: ct);
        Assert.Contains(synapses, static s => s.Id.StartsWith("stdp:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T18_HeterogeneousTransformToStrictSinkNeverSynthesizesTypeUnsafeShortcut()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t18");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Transform, "t1", ct);
        _ = await MountAsync(client, brainId, StrictSink, "strict1", ct);

        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", signalType: "entry", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r1-t1", Relay, "r1", Transform, "t1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "t1-strict1", Transform, "t1", StrictSink, "strict1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "entry", "ch18", "payload", ct: ct);
        var reply = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Contains("strict:payload:transformed", reply.Payload, StringComparison.Ordinal);

        var learned = await LearnAsync(client, brainId, reply.CauseId, 1.0f, ct);
        Assert.DoesNotContain(learned.Synapses, static s =>
            s.Id.StartsWith("stdp:", StringComparison.Ordinal)
            && s.Source.Contains("r1", StringComparison.Ordinal)
            && s.Target.Contains("strict1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T19_NegativeOutcomeNeverSynthesizesStdpShortcuts()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t19");
        await using var client = await ConnectAsync(ct);

        await SetupThreeHopChainAsync(client, brainId, ct);

        var prop = await PropagateAsync(client, brainId, "entry", "ch19", "neg", ct: ct);
        var causeId = prop.Impulses.First(static i => i.SignalType == "BrainReplySignal").CauseId;
        var learned = await LearnAsync(client, brainId, causeId, -1.0f, ct);

        Assert.DoesNotContain(learned.Synapses, static s => s.Id.StartsWith("stdp:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T20_StdpShortcutContinuesDeliveringValidReplyAfterDetourDisconnect()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t20");
        await using var client = await ConnectAsync(ct);

        await SetupThreeHopChainAsync(client, brainId, ct);

        for (var i = 0; i < 4; i++)
        {
            var prop = await PropagateAsync(client, brainId, "entry", "ch20", $"train-{i}", ct: ct);
            var cause = prop.Impulses.First(static imp => imp.SignalType == "BrainReplySignal").CauseId;
            _ = await LearnAsync(client, brainId, cause, 1.0f, ct);
        }

        _ = await DisconnectSynapseAsync(client, brainId, "r2-s1", ct);

        var directProp = await PropagateAsync(client, brainId, "entry", "ch20", "after-cut", ct: ct);
        var reply = Assert.Single(directProp.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Contains("after-cut", reply.Payload, StringComparison.Ordinal);
    }

    private static async Task SetupThreeHopChainAsync(ModelContextProtocol.Client.McpClient client, string brainId, CancellationToken ct)
    {
        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Relay, "r2", ct);
        _ = await MountAsync(client, brainId, Sink, "s1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", signalType: "entry", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r1-r2", Relay, "r1", Relay, "r2", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r2-s1", Relay, "r2", Sink, "s1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
    }
}
