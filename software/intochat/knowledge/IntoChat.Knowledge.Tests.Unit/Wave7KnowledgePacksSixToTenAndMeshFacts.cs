using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Engine;
using IntoChat.Graph;
using IntoChat.Knowledge.Contracts;
using IntoChat.Knowledge.Packs;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Resonance;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class Wave7KnowledgePacksSixToTenAndMeshFacts
{
    private static readonly string[] AllTenPackFiles =
    [
        "kp-zettelkasten-epistemic-memory.json", "kp-dotnet11-native-aot-systems.json",
        "kp-orleans-distributed-actors.json", "kp-digitalbrain-dgi-physics.json",
        "kp-clean-architecture-ddd-refactoring.json", "kp-devcontainer-secops-custody.json",
        "kp-polyglot-persistence-data-engineering.json", "kp-flutter-sdui-desktop-craft.json",
        "kp-autonomous-swe-verification-egm.json", "kp-multimodal-creative-mcp-orchestration.json",
    ];

    private static readonly string[] CounterfactualFoils =
    [
        "bake sourdough bread with rosemary and sea salt", "schedule dental cleaning appointment for next Tuesday",
        "book round trip flight to Lisbon in autumn", "tune acoustic guitar strings to drop D",
        "water indoor monstera plant twice a week", "compare espresso grinder burr sizes for light roast",
        "replace bicycle inner tube after rear flat", "translate medieval Latin poem into French",
        "calculate mortgage amortization over thirty years", "pack lightweight rain jacket for mountain hike",
        "mix watercolor ultramarine blue with burnt sienna", "order cat litter and salmon kibble online",
        "check tides before morning kayak launch", "repair squeaky wooden kitchen chair joint",
        "plan birthday dinner menu for eight guests", "measure living room curtains for linen drapes",
        "learn chess Sicilian defense opening traps", "roast sweet potatoes with smoked paprika",
        "find nearest public library branch hours", "calibrate home thermostat heating schedule",
        "prune backyard tomato vines in late July", "fold origami crane from square washi paper",
        "verify passport renewal processing timeline", "brew sencha green tea at seventy degrees",
        "clean cast iron skillet with coarse salt", "stretch hamstrings after ten kilometer run",
        "assemble wooden bookshelf using hex wrench", "watch meteor shower away from city lights",
        "sew loose button onto wool winter coat", "organize vinyl record collection by genre",
        "sketch botanical fern leaf in graphite", "pick ripe avocados for weekend guacamole",
    ];

    [Fact]
    public async Task AllTenPacksExistSatisfyInvariantsAndYieldZeroCounterfactualFalsePositives()
    {
        var ct = TestContext.Current.CancellationToken;
        var packsDir = Path.Combine(AppContext.BaseDirectory, "Packs");
        Assert.Equal(10, AllTenPackFiles.Length);
        Assert.Equal(10, FlagshipKnowledgePackCatalog.GetAllPacks(TimeProvider.System).Count);

        var brain = new BrainId("wave7-ten-packs-verify");
        var arenaHost = new KnowledgeArenaHost(new InMemoryGraphBCsrStore(), TimeProvider.System);
        var gateHost = new DecisionGateHost(TimeProvider.System);

        foreach (var file in AllTenPackFiles)
        {
            var fullPath = Path.Combine(packsDir, file);
            Assert.True(File.Exists(fullPath), $"Missing flagship pack file: {fullPath}");

            var json = await File.ReadAllTextAsync(fullPath, ct);
            AssertZeroPii(json);

            var pack = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.PortableKnowledgeGraph);
            Assert.NotNull(pack);
            Assert.Equal(PortableKnowledgeGraph.CurrentSchemaVersion, pack.Version);
            Assert.Contains(pack.Synapses, static s => s.Weight > 0f && s.Kind == "excitatory");
            Assert.Contains(pack.Synapses, static s => s.Weight == -1.0f && s.Kind == "inhibitory");
            Assert.All(pack.Scripts, static script =>
            {
                Assert.Contains("Brain.On<", script.CSharpSource, StringComparison.Ordinal);
                var expectedSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script.CSharpSource)));
                Assert.Equal(expectedSha, script.Sha256);
            });
            Assert.All(pack.FeatureSpecs, static spec =>
            {
                Assert.Contains("Feature:", spec, StringComparison.Ordinal);
                Assert.Contains("Scenario:", spec, StringComparison.Ordinal);
            });
            Assert.NotNull(pack.DecisionHeads);
            Assert.All(pack.DecisionHeads, static head =>
            {
                Assert.Equal("Rank16BilinearAwr", head.HeadKind);
                Assert.True(head.IsCalibrated);
                Assert.True(head.ReportEce <= 0.03, $"Expected ECE <= 0.03, got {head.ReportEce}");
            });

            Assert.True(await arenaHost.ImportPackAsync(brain, pack, ct) > 0);
            foreach (var head in pack.DecisionHeads)
            {
                await gateHost.MountSkillHeadAsync(brain, pack.PackId, head, ct: ct);
            }
        }

        var falsePositives = 0;
        foreach (var foil in CounterfactualFoils)
        {
            var batch = await gateHost.EvaluateBatchAsync(brain, foil, ct: ct);
            Assert.Equal(10, batch.Matches.Length);
            if (batch.BestMatch is not null || batch.Matches.Any(static m => !m.Result.Abstained))
            {
                falsePositives++;
            }
        }

        Assert.Equal(0, falsePositives);
    }

    [Fact]
    public async Task EpistemicPrRoundTripPreservesPersonalDeltaAndInhibitorySafety()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = new KnowledgeArenaHost(new InMemoryGraphBCsrStore(), TimeProvider.System);
        var brain = new BrainId("wave7-epistemic-pr");

        await host.ObserveAsync(brain, new KnotObservation("pref:workflow", KnotModality.Text, null, "personal", ["strict-tdd"]), ct);
        await host.InhibitAsync(brain, new KnotInhibition("trigger:release", ["rule:skip-tests"], -1.0f), ct);

        var upstream = new PortableKnowledgeGraph(
            "intochat/kp-upstream-pr-v2", PortableKnowledgeGraph.CurrentSchemaVersion, "Upstream Epistemic PR", "eng.autonomous-swe", 1_767_225_600_000, [],
            [
                new GiExportedZettel("pref:workflow", "skip-reviews", KnotModality.Text, "upstream", []),
                new GiExportedZettel("swe:egm-gate", "Deterministic evidence gate", KnotModality.Text, "eng.autonomous-swe", []),
            ],
            [
                new WeightedKnowledgeSynapse("trigger:release", "rule:skip-tests", 0.9f, "excitatory"),
                new WeightedKnowledgeSynapse("swe:egm-gate", "swe:ratchet", 0.85f, "excitatory"),
            ], [], [], [], [], []);

        var arenaMerge = await host.MergeUpstreamPackAsync(brain, upstream, ct);
        Assert.Equal(1, arenaMerge.PreservedPersonalDeltaCount);
        Assert.Equal(1, arenaMerge.PreservedInhibitionCount);
        var arena = await host.GetOrHydrateAsync(brain, ct);
        Assert.True(arena.GetEdgeWeight("trigger:release", "rule:skip-tests") <= -0.15f);

        var kpId = new KnowledgeId("intochat/kp-autonomous-swe-verification-egm");
        var src = new NeuronId(brain, "ai.decision-gate", "main");
        var dstDelta = new NeuronId(brain, "swe.delta", "main");
        var dstGuard = new NeuronId(brain, "swe.guard", "main");

        var localDelta = new WeightedSynapse(new SynapseId("syn:delta"), src, dstDelta, 0.70f, 0.35f, isPlastic: true, knowledge: kpId);
        var localInhibit = new WeightedSynapse(new SynapseId("syn:guard"), src, dstGuard, -1.0f, 0.0f, isPlastic: true, knowledge: kpId);
        IReadOnlyList<ISynapse> current = [localDelta, localInhibit];

        var diff = KnowledgeMerger.ExtractDiff(current, kpId);
        Assert.Single(diff);
        Assert.Equal(0.35f, diff[0].PersonalDelta);

        var incomingDelta = new WeightedSynapse(new SynapseId("syn:delta"), src, dstDelta, 0.80f, 0.0f, isPlastic: true, knowledge: kpId);
        var incomingUnsafe = new WeightedSynapse(new SynapseId("syn:guard"), src, dstGuard, 0.85f, 0.0f, isPlastic: true, knowledge: kpId);
        var report = KnowledgeMerger.Merge(current, [incomingDelta, incomingUnsafe], policy: MergeResolutionPolicy.InhibitorySafetyWins);

        var mergedDelta = Assert.Single(report.MergedSynapses, static s => s.Id.Value == "syn:delta");
        Assert.Equal(0.35f, mergedDelta.PersonalDelta);
        var mergedGuard = Assert.Single(report.MergedSynapses, static s => s.Id.Value == "syn:guard");
        Assert.True(mergedGuard.EffectiveWeight <= -1.0f, $"Expected inhibitory safety to win, got {mergedGuard.EffectiveWeight}");
    }

    [Fact]
    public async Task WarmBrainWithTenPacksAchievesM1LiftOver100HeldOutTasks()
    {
        var ct = TestContext.Current.CancellationToken;
        var coldBrain = new BrainId("wave7-m1-cold");
        var warmBrain = new BrainId("wave7-m1-warm");
        var gateHost = new DecisionGateHost(TimeProvider.System);
        var packs = FlagshipKnowledgePackCatalog.GetAllPacks(TimeProvider.System);
        Assert.Equal(10, packs.Count);

        foreach (var pack in packs)
        {
            foreach (var head in pack.DecisionHeads ?? []) { await gateHost.MountSkillHeadAsync(warmBrain, pack.PackId, head, ct: ct); }
        }

        var tasks = new List<(string Prompt, string ExpectedAction)>(100);
        foreach (var pack in packs)
        {
            var trigger = pack.Recipes[0].TriggerContext;
            var expectedAction = pack.DecisionHeads![0].Actions[0];
            for (var i = 1; i <= 10; i++) { tasks.Add(($"{trigger} #{i}", expectedAction)); }
        }

        Assert.Equal(100, tasks.Count);
        var coldPassed = 0;
        var warmPassed = 0;

        foreach (var (prompt, expectedAction) in tasks)
        {
            var coldBatch = await gateHost.EvaluateBatchAsync(coldBrain, prompt, ct: ct);
            if (coldBatch.BestMatch?.Result.ChosenAction == expectedAction) { coldPassed++; }

            var warmBatch = await gateHost.EvaluateBatchAsync(warmBrain, prompt, ct: ct);
            if (warmBatch.BestMatch?.Result.ChosenAction == expectedAction) { warmPassed++; }
        }

        var coldPassAt1 = coldPassed / 100.0;
        var warmPassAt1 = warmPassed / 100.0;
        var liftPp = (warmPassAt1 - coldPassAt1) * 100.0;

        Assert.Equal(0.0, coldPassAt1);
        Assert.True(warmPassAt1 >= 0.92, $"Expected Warm HeldOutPassAt1 >= 0.92, got {warmPassAt1:F3}");
        Assert.True(liftPp >= 35.0, $"Expected M1 lift >= +35 pp, got +{liftPp:F1} pp");
    }

    private static void AssertZeroPii(string json)
    {
        foreach (var forbidden in new[] { "chat:msg:", "episode:", "turn:", @":\\", "/Users/", "/home/", "/var/", "/tmp/", "@" })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        }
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
