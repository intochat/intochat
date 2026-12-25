using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class Wave5SystemOneAndMergerFacts
{
    [Fact]
    public async Task SystemOneFastPathFiresSubMillisecondAfterPositiveReflex()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = new KnowledgeArenaHost(new InMemoryGraphBCsrStore());
        var brain = new BrainId("alice");

        var learned = await host.LearnReflexOutcomeAsync(
            brain,
            utterance: "deploy staging cluster now",
            routeId: "rule:deploy-staging",
            groundedReply: "Staging deployment triggered.",
            valence: 0.95f,
            anchor: "conversations/ops",
            ct: ct);

        Assert.True(learned);

        // Warm JIT once, then measure sub-ms hot path.
        _ = await host.EvaluateTurnAsync(brain, "deploy staging cluster now", "chat", "conversations/ops", ct);
        var outcome = await host.EvaluateTurnAsync(brain, "deploy staging cluster now", "chat", "conversations/ops", ct);

        Assert.True(outcome.HitFastPath);
        Assert.Equal("rule:deploy-staging", outcome.WinningRuleId);
        Assert.Equal("Staging deployment triggered.", outcome.GroundedReplyText);
        Assert.True(outcome.ElapsedMilliseconds < 1.0, $"Expected <1ms fast-path, got {outcome.ElapsedMilliseconds:F3}ms");

        var snapshot = await host.SnapshotAsync(brain, ct);
        Assert.Equal(2, snapshot.System1FastPathHits);
        Assert.True(snapshot.LastFastPathLatencyMs < 1.0);
    }

    [Fact]
    public async Task NegativeInhibitionImmediatelyBlocksSystemOneFastPath()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = new KnowledgeArenaHost(new InMemoryGraphBCsrStore());
        var brain = new BrainId("bob");

        await host.LearnReflexOutcomeAsync(
            brain,
            utterance: "restart prod database",
            routeId: "rule:restart-db",
            groundedReply: "Restarting prod DB.",
            valence: 0.95f,
            anchor: "conversations/ops",
            ct: ct);

        var inhibited = await host.LearnReflexOutcomeAsync(
            brain,
            utterance: "restart prod database",
            routeId: "rule:restart-db",
            groundedReply: string.Empty,
            valence: -1.0f,
            anchor: "conversations/ops",
            ct: ct);

        Assert.True(inhibited);

        var outcome = await host.EvaluateTurnAsync(brain, "restart prod database", "chat", "conversations/ops", ct);
        Assert.False(outcome.HitFastPath);
        Assert.Null(outcome.WinningRuleId);

        var snapshot = await host.SnapshotAsync(brain, ct);
        Assert.Equal(1, snapshot.RejectedPoisonedRuleCount);
        Assert.Equal(1, snapshot.System2TeacherEscalations);
    }

    [Fact]
    public async Task ExportPackStripsPrivateTranscriptsAndLocalPaths()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = new KnowledgeArenaHost(new InMemoryGraphBCsrStore());
        var brain = new BrainId("carol");

        await host.ObserveAsync(brain, new KnotObservation("chat:msg:t1:1", KnotModality.Text, null, "conversations/t1", ["domain:clean"]), ct);
        await host.ObserveAsync(brain, new KnotObservation("episode:run-42", KnotModality.Text, null, "conversations/t1", ["domain:clean"]), ct);
        await host.ObserveAsync(brain, new KnotObservation("turn:99", KnotModality.Text, null, "conversations/t1", ["domain:clean"]), ct);
        await host.ObserveAsync(brain, new KnotObservation(@"C:\Users\carol\secrets.txt", KnotModality.Text, null, "files", []), ct);
        await host.ObserveAsync(brain, new KnotObservation("/Users/carol/.ssh/id_rsa", KnotModality.Text, null, "files", []), ct);
        await host.ObserveAsync(brain, new KnotObservation("domain:clean-zettel", KnotModality.Text, null, "knowledge/arch", []), ct);

        var pack = await host.ExportPackAsync(brain, "clean-pack", ct: ct);

        Assert.Contains(pack.Zettels, static z => z.KnotId == "domain:clean-zettel");
        Assert.DoesNotContain(pack.Zettels, static z => z.KnotId.StartsWith("chat:msg:", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(pack.Zettels, static z => z.KnotId.StartsWith("episode:", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(pack.Zettels, static z => z.KnotId.StartsWith("turn:", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(pack.Zettels, static z => z.KnotId.Contains(@":\", StringComparison.Ordinal));
        Assert.DoesNotContain(pack.Zettels, static z => z.KnotId.Contains("/Users/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MergeUpstreamPackPreservesPersonalDeltaAndLocalInhibitions()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = new KnowledgeArenaHost(new InMemoryGraphBCsrStore());
        var brain = new BrainId("dave");

        await host.ObserveAsync(brain, new KnotObservation("pref:coffee", KnotModality.Text, null, "personal", ["oat-cortado"]), ct);
        await host.InhibitAsync(brain, new KnotInhibition("trigger:deploy", ["rule:unsafe-force-push"], -1.0f), ct);

        var upstream = new PortableKnowledgeGraph(
            PackId: "upstream-v2",
            Version: PortableKnowledgeGraph.CurrentSchemaVersion,
            Title: "Upstream Pack",
            Domain: "engineering",
            ExportedAtUnixMs: 1_700_000_000_000,
            SharedNeurons: [],
            Zettels:
            [
                new GiExportedZettel("pref:coffee", "espresso", KnotModality.Text, "upstream", ["espresso"]),
                new GiExportedZettel("arch:orleans-grains", "Orleans grains", KnotModality.Text, "engineering", []),
            ],
            Synapses:
            [
                new WeightedKnowledgeSynapse("trigger:deploy", "rule:unsafe-force-push", 0.9f, "excitatory"),
                new WeightedKnowledgeSynapse("arch:orleans-grains", "arch:actor-model", 0.8f, "excitatory"),
            ],
            Recipes: [],
            Rules: [],
            Scripts: [],
            FeatureSpecs: [],
            DecisionHeads: []);

        var merge = await host.MergeUpstreamPackAsync(brain, upstream, ct);

        Assert.Equal("upstream-v2", merge.PackId);
        Assert.Equal(1, merge.MergedKnotCount);
        Assert.Equal(1, merge.MergedSynapseCount);
        Assert.Equal(1, merge.PreservedPersonalDeltaCount);
        Assert.Equal(1, merge.PreservedInhibitionCount);

        var arena = await host.GetOrHydrateAsync(brain, ct);
        Assert.True(arena.GetEdgeWeight("trigger:deploy", "rule:unsafe-force-push") <= -0.15f);
        Assert.True(arena.GetEdgeWeight("arch:orleans-grains", "arch:actor-model") > 0.7f);
    }

    private sealed class InMemoryGraphBCsrStore : IGraphBCsrStore
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

        public ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
            => ValueTask.FromResult(_blobs.TryGetValue(brain.Value, out var bytes) ? bytes : null);

        public ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> csrBinary, CancellationToken ct = default)
        {
            _blobs[brain.Value] = csrBinary.ToArray();
            return ValueTask.CompletedTask;
        }
    }
}
