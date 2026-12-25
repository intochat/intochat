using DigitalBrain;
using IntoChat.AI.Decisions;
using IntoChat.AI.Resonance;
using IntoChat.Graph;
using IntoChat.Knowledge;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class Wave8System1DurabilityFacts
{
    [Fact]
    public async Task DecisionGateSnapshotStore_PersistsCompiledHeadAndInhibitionAcrossRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-gate-w8-{Guid.NewGuid():N}");
        var brain = new BrainId("owner-w8");

        try
        {
            var host1 = new DecisionGateHost(TimeProvider.System, new DecisionGateSnapshotStore(tempDir));
            DecisionOutcomeResult? lastReceipt = null;
            for (var i = 0; i < 8; i++)
            {
                lastReceipt = await host1.RecordOutcomeWithReceiptAsync(
                    brain,
                    new DecisionOutcome("routing.fastpath", "compile sovereign decision head", "local_reflex", 1.0),
                    ct);
            }

            Assert.NotNull(lastReceipt);
            Assert.True(lastReceipt.TriggeredRecompile);
            Assert.True(File.Exists(DecisionGateSnapshotStore.ResolveSnapshotPath(tempDir, brain)));

            await host1.InhibitSkillHeadAsync(brain, "skill.retired", true, ct);

            var host2 = new DecisionGateHost(TimeProvider.System, new DecisionGateSnapshotStore(tempDir));
            var heads = await host2.ReadHeadsAsync(brain, ct);
            Assert.Single(heads);
            Assert.Equal("routing.fastpath", heads[0].Domain);

            var eval = await host2.EvaluateAsync(
                brain,
                new DecisionStimulus("routing.fastpath", "compile sovereign decision head", ["local_reflex"]),
                ct);
            Assert.False(eval.Abstained);
            Assert.Equal("local_reflex", eval.ChosenAction);
            Assert.True(eval.ElapsedMs < 5.0, $"Expected fast-path < 5ms, got {eval.ElapsedMs:F3}ms");
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task GraphBInhibitionEdges_SurviveCsrRestartAndCountInhibitoryEdges()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-csr-w8-{Guid.NewGuid():N}");
        var brain = new BrainId("owner-w8-csr");

        try
        {
            var host1 = new KnowledgeArenaHost(new FileSystemGraphBCsrStore(tempDir), TimeProvider.System);
            _ = await host1.ObserveAsync(brain, new KnotObservation("ctx:wave8", KnotModality.Text, null, "tests", ["target:a"]), ct);
            var inhibited = await host1.InhibitAsync(brain, new KnotInhibition("ctx:wave8", ["old:legacy"], -1.0f), ct);
            Assert.Equal(1, inhibited);

            var host2 = new KnowledgeArenaHost(new FileSystemGraphBCsrStore(tempDir), TimeProvider.System);
            var arena = await host2.GetOrHydrateAsync(brain, ct);
            Assert.True(arena.NodeCount >= 3);
            Assert.True(arena.CountInhibitoryEdges() >= 1);
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }
}
