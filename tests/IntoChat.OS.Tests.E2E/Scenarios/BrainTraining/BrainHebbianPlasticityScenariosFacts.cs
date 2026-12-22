using static IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining.BrainTrainingMcpHarness;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining;

public sealed class BrainHebbianPlasticityScenariosFacts
{
    [Fact]
    public async Task T07_PositiveOutcomeReinforcesActivePlasticSynapsePersonalDelta()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t07");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-e1", "*", null, Echo, "e1", mode: "plastic", baseWeight: 0.50f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch7", "good", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;

        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);
        var syn = Assert.Single(learned.Synapses, static s => s.Id == "p-e1");
        Assert.Equal(0.50f, syn.BaseWeight, 3);
        Assert.True(syn.PersonalDelta > 0f, $"Expected PersonalDelta > 0, got {syn.PersonalDelta}");
        Assert.True(syn.EffectiveWeight > 0.50f, $"Expected EffectiveWeight > 0.50, got {syn.EffectiveWeight}");
    }

    [Fact]
    public async Task T08_NegativeOutcomeSuppressesFaultyPlasticTrajectory()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t08");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-fault", "*", null, Echo, "e1", mode: "plastic", baseWeight: 0.65f, isPlastic: true, ct: ct);

        for (var i = 0; i < 12; i++)
        {
            var prop = await PropagateAsync(client, brainId, "training", "ch8", $"bad-{i}", ct: ct);
            var reply = prop.Impulses.FirstOrDefault(static imp => imp.SignalType == "BrainReplySignal");
            if (reply is null)
            {
                break;
            }

            _ = await LearnAsync(client, brainId, reply.CauseId, -1.0f, ct);
        }

        var finalProp = await PropagateAsync(client, brainId, "training", "ch8", "after-suppression", ct: ct);
        Assert.DoesNotContain(finalProp.Impulses, static i => i.SignalType == "BrainReplySignal");
    }

    [Fact]
    public async Task T09_ZeroCrossingPlasticityRecoversFromZeroEffectiveWeight()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t09");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "pin-coact", "*", null, Echo, "e1", mode: "pin", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-zero", "*", null, Echo, "e1", mode: "plastic", baseWeight: 0f, personalDelta: 0f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch9", "zero-cross", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;

        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);
        var syn = Assert.Single(learned.Synapses, static s => s.Id == "p-zero");
        Assert.True(syn.PersonalDelta > 0f, $"Expected zero-crossing plasticity to lift PersonalDelta > 0, got {syn.PersonalDelta}");
    }

    [Fact]
    public async Task T10_UnactivatedTargetNeuronReceivesZeroSpuriousPlasticity()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t10");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "s-silent", ct);
        _ = await MountAsync(client, brainId, Echo, "s-active", ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-silent", "*", null, Echo, "s-silent", mode: "plastic", baseWeight: 0.05f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-active", "*", null, Echo, "s-active", mode: "plastic", baseWeight: 0.70f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch10", "selective", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;

        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);
        var silent = Assert.Single(learned.Synapses, static s => s.Id == "p-silent");
        var active = Assert.Single(learned.Synapses, static s => s.Id == "p-active");
        Assert.Equal(0f, silent.PersonalDelta, 4);
        Assert.True(active.PersonalDelta > 0f);
    }

    [Fact]
    public async Task T11_MultiHopTemporalDiscountAssignsStrongerCreditToEarlierHops()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t11");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Relay, "r2", ct);
        _ = await MountAsync(client, brainId, Sink, "s1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "hop0", "*", null, Relay, "r1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, signalType: "entry", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "hop1", Relay, "r1", Relay, "r2", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "hop2", Relay, "r2", Sink, "s1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "entry", "ch11", "chain", ct: ct);
        var causeId = prop.Impulses.First(static i => i.SignalType == "BrainReplySignal").CauseId;

        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);
        var h0 = Assert.Single(learned.Synapses, static s => s.Id == "hop0");
        var h1 = Assert.Single(learned.Synapses, static s => s.Id == "hop1");
        var h2 = Assert.Single(learned.Synapses, static s => s.Id == "hop2");
        Assert.True(h0.PersonalDelta > h1.PersonalDelta && h1.PersonalDelta > h2.PersonalDelta && h2.PersonalDelta > 0f,
            $"Expected hop0 ({h0.PersonalDelta}) > hop1 ({h1.PersonalDelta}) > hop2 ({h2.PersonalDelta}) > 0.");
    }

    [Fact]
    public async Task T12_EffectiveWeightClampsStrictlyWithinMinusOneToPlusOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t12");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-clamp", "*", null, Echo, "e1", mode: "plastic", baseWeight: 0.80f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch12", "clamp", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;

        for (var i = 0; i < 15; i++)
        {
            var res = await LearnAsync(client, brainId, causeId, 1.0f, ct);
            var syn = Assert.Single(res.Synapses, static s => s.Id == "p-clamp");
            Assert.InRange(syn.EffectiveWeight, -1.0f, 1.0f);
        }
    }

    [Fact]
    public async Task T13_RowExcitatoryBudgetHomeostasisNormalizesPlasticFanoutOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t13");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", ct: ct);
        for (var i = 1; i <= 8; i++)
        {
            var key = $"p{i}";
            _ = await MountAsync(client, brainId, Echo, key, ct);
            _ = await ConnectSynapseAsync(client, brainId, $"row-{key}", Relay, "r1", Echo, key, mode: "plastic", baseWeight: 0.85f, isPlastic: true, ct: ct);
        }

        _ = await MountAsync(client, brainId, Echo, "pinned", ct);
        _ = await MountAsync(client, brainId, Echo, "inhibited", ct);
        _ = await ConnectSynapseAsync(client, brainId, "row-pin", Relay, "r1", Echo, "pinned", mode: "pin", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "row-inh", Relay, "r1", Echo, "inhibited", mode: "inhibit", baseWeight: 0.80f, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch13", "budget", ct: ct);
        var causeId = prop.Impulses.First(static i => i.SignalType == "BrainReplySignal").CauseId;
        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);

        var plasticSum = learned.Synapses.Where(static s => s.Id.StartsWith("row-p", StringComparison.Ordinal) && s.IsPlastic).Sum(static s => s.EffectiveWeight);
        var pinSyn = Assert.Single(learned.Synapses, static s => s.Id == "row-pin");
        var inhSyn = Assert.Single(learned.Synapses, static s => s.Id == "row-inh");
        Assert.True(plasticSum <= 4.01f, $"Expected plastic row sum <= budget, got {plasticSum}");
        Assert.Equal(1.0f, pinSyn.EffectiveWeight, 3);
        Assert.Equal(-0.80f, inhSyn.EffectiveWeight, 3);
    }

    [Fact]
    public async Task T14_NeutralValenceAndUnknownCauseIdAreDeterministicNoOps()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t14");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-noop", "*", null, Echo, "e1", mode: "plastic", baseWeight: 0.55f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch14", "noop", ct: ct);
        var causeId = Assert.Single(prop.Impulses, static i => i.SignalType == "BrainReplySignal").CauseId;

        var zeroLearn = await LearnAsync(client, brainId, causeId, 0f, ct);
        var syn1 = Assert.Single(zeroLearn.Synapses, static s => s.Id == "p-noop");
        Assert.Equal(0f, syn1.PersonalDelta, 4);

        var unknownLearn = await LearnAsync(client, brainId, "00000000000000000000000000000001", 1.0f, ct);
        var syn2 = Assert.Single(unknownLearn.Synapses, static s => s.Id == "p-noop");
        Assert.Equal(0f, syn2.PersonalDelta, 4);
    }
}
