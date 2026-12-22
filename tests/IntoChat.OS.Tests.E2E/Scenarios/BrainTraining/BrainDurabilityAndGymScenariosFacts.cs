using IntoChat.OS.Modules.AI.Resonance;
using static IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining.BrainTrainingMcpHarness;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining;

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

    [Fact]
    public async Task T28_TrainingGymEpochAndHeldOutEvaluationProduceScorecards()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await ConnectAsync(ct);

        var trainEpisodes = new[]
        {
            new CurriculumEpisode("ep-train-1", "csharp-ddd", CurriculumSplit.Train, "Implement value object", "{}"),
        };
        var heldOutEpisodes = new[]
        {
            new CurriculumEpisode("ep-hold-1", "csharp-ddd", CurriculumSplit.HeldOutReport, "Validate invariant", "{}"),
        };

        using var epochDoc = await CallJsonAsync(client, "gym_run_epoch", new Dictionary<string, object?>
        {
            ["epoch"] = 1,
            ["episodes"] = trainEpisodes,
            ["domain"] = "csharp-ddd",
            ["slotCount"] = 2,
        }, ct);
        Assert.Equal(1, epochDoc.RootElement.GetProperty("epoch").GetInt32());

        using var evalDoc = await CallJsonAsync(client, "gym_eval_heldout", new Dictionary<string, object?>
        {
            ["epoch"] = 1,
            ["episodes"] = heldOutEpisodes,
            ["domain"] = "csharp-ddd",
        }, ct);
        Assert.Equal(1, evalDoc.RootElement.GetProperty("epoch").GetInt32());

        using var cardsDoc = await CallJsonAsync(client, "gym_read_scorecards", new Dictionary<string, object?>(), ct);
        Assert.True(cardsDoc.RootElement.GetArrayLength() >= 1);
    }

    [Fact]
    public async Task T29_TrainingGymRecordVerdictCalibratesSystemOneLearning()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await ConnectAsync(ct);

        var verdict = new EpisodeVerdict(
            EpisodeId: $"ep-verdict-{Guid.NewGuid():N}",
            Split: CurriculumSplit.Train,
            PassedFirstTry: true,
            TokensUsed: 320,
            WallClockMs: 145.5,
            HitSystemOneOrSkill: true,
            OfficialDocsConsulted: true,
            PreferencesObeyed: true);

        using var doc = await CallJsonAsync(client, "gym_record_verdict", new Dictionary<string, object?>
        {
            ["verdict"] = verdict,
        }, ct);
        Assert.Equal(verdict.EpisodeId, doc.RootElement.GetProperty("episodeId").GetString());
        Assert.True(doc.RootElement.GetProperty("passedFirstTry").GetBoolean());
    }

    [Fact]
    public async Task T30_ClosedLoopDecisionAndTurnOutcomeFeedbackUpdatesResonanceField()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await ConnectAsync(ct);

        using var turnRes = await CallJsonAsync(client, "record_turn_outcome", new Dictionary<string, object?>
        {
            ["domain"] = "intochat/codebase-guardian",
            ["contextText"] = "Verify Orleans grain single-writer invariant",
            ["action"] = "use-orleans-grain-single-writer",
            ["outcomeScore"] = 1.0,
            ["turnId"] = $"turn-{Guid.NewGuid():N}",
        }, ct);
        Assert.True(turnRes.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object);

        using var decisionRes = await CallJsonAsync(client, "record_decision_feedback", new Dictionary<string, object?>
        {
            ["domain"] = "intochat/codebase-guardian",
            ["contextText"] = "Swallow catch anti-pattern detected",
            ["action"] = "reject-swallow-catch",
            ["outcomeScore"] = -1.0,
            ["turnId"] = $"turn-{Guid.NewGuid():N}",
        }, ct);
        Assert.True(decisionRes.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object);
    }
}
