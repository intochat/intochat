using IntoChat.Modules.AI.Resonance;
using static IntoChat.Kernel.Tests.E2E.Scenarios.BrainTraining.BrainTrainingMcpHarness;

namespace IntoChat.Kernel.Tests.E2E.Scenarios.BrainTraining;

public sealed class BrainDurabilityAndGymScenariosFacts
{
    [Fact]
    public async Task T26_ReferentialTransparencyProducesBitForBitIdenticalCauseIdAndImpulses()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t26");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Sink, "s1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r1-s1", Relay, "r1", Sink, "s1", mode: "plastic", baseWeight: 0.70f, isPlastic: true, ct: ct);

        var first = await PropagateAsync(client, brainId, "training", "ch26", "deterministic-payload", ct: ct);
        var second = await PropagateAsync(client, brainId, "training", "ch26", "deterministic-payload", ct: ct);

        Assert.Equal(first.Impulses.Length, second.Impulses.Length);
        for (var i = 0; i < first.Impulses.Length; i++)
        {
            Assert.Equal(first.Impulses[i].CauseId, second.Impulses[i].CauseId);
            Assert.Equal(first.Impulses[i].Source, second.Impulses[i].Source);
            Assert.Equal(first.Impulses[i].SignalType, second.Impulses[i].SignalType);
            Assert.Equal(first.Impulses[i].Payload, second.Impulses[i].Payload);
        }
    }

    [Fact]
    public async Task T27_PostgresPersistenceStorePersistsMountedNeuronsLearnedDeltasAndStdpShortcuts()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t27");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Relay, "r2", ct);
        _ = await MountAsync(client, brainId, Sink, "s1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r1-r2", Relay, "r1", Relay, "r2", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r2-s1", Relay, "r2", Sink, "s1", mode: "plastic", baseWeight: 0.75f, isPlastic: true, ct: ct);

        var prop = await PropagateAsync(client, brainId, "training", "ch27", "persist-me", ct: ct);
        var causeId = prop.Impulses.First(static i => i.SignalType == "BrainReplySignal").CauseId;
        var learned = await LearnAsync(client, brainId, causeId, 1.0f, ct);

        var reloaded = await ReloadFromPostgresAsync(client, brainId, ct);
        Assert.False(string.IsNullOrWhiteSpace(reloaded.PersistenceStoreType));
        Assert.True(reloaded.PersistedNeuronCount >= 3, $"Expected >= 3 persisted neurons, got {reloaded.PersistedNeuronCount}");
        Assert.True(reloaded.PersistedSynapseCount >= learned.Synapses.Length);

        foreach (var expected in learned.Synapses)
        {
            var actual = Assert.Single(reloaded.Synapses, s => s.Id == expected.Id);
            Assert.Equal(expected.BaseWeight, actual.BaseWeight, 4);
            Assert.Equal(expected.PersonalDelta, actual.PersonalDelta, 4);
        }
    }
}
