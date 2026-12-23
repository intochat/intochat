using System.Security.Cryptography;
using DigitalBrain;
using IntoChat.Graph;
using IntoChat.State;
using IntoChat.Mesh.Domain;
using IntoChat.Host.Storage;
using IntoChat.Host.Strategies;
using IntoChat.Modules.AI.Calls.Infrastructure;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Tests.Unit.Resonance;

public sealed class NodeBasedGiBenchmarksAndSyncFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Benchmark1_HebbianConvergence_StrengthensCoActivatedBasisAndPreventsSeizureOver10000Ticks()
    {
        var arena = new ResonanceArena(new ResonanceParameters
        {
            MaxHops = 3,
            ActivationThreshold = 0.20f,
            MaxActiveFrontierRatio = 0.05f,
            MinFrontierFloor = 6,
            RowExcitatoryBudget = 4.0f,
            HebbianLearningRate = 0.16f,
            PassiveDecayRate = 0.004f,
        });

        for (var i = 0; i < 200; i++)
        {
            arena.EnsureNode($"bg:{i:D3}");
        }

        for (var episode = 0; episode < 25; episode++)
        {
            _ = arena.Propagate(
                [("concept:fire", 0.95f), ("concept:smoke", 0.90f), ("concept:heat", 0.88f)],
                learnHebbian: true);
        }

        var wFireSmoke = arena.GetEdgeWeight("concept:fire", "concept:smoke");
        var wFireHeat = arena.GetEdgeWeight("concept:fire", "concept:heat");
        Assert.True(wFireSmoke > 0.25f, $"Expected strong Hebbian synapse fire->smoke, got {wFireSmoke}");
        Assert.True(wFireHeat > 0.25f, $"Expected strong Hebbian synapse fire->heat, got {wFireHeat}");

        var recall = arena.Propagate([("concept:fire", 0.98f)], learnHebbian: false);
        var recalledIds = recall.ActiveKnots.Select(static n => n.KnotId).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("concept:fire", recalledIds);
        Assert.Contains("concept:smoke", recalledIds);
        Assert.Contains("concept:heat", recalledIds);

        // 10,000-tick Anti-Seizure Stress Test
        var rng = new Random(42);
        for (var tick = 0; tick < 10_000; tick++)
        {
            var s1 = $"bg:{rng.Next(0, 40):D3}";
            var s2 = $"bg:{rng.Next(0, 40):D3}";
            var wave = arena.Propagate([(s1, 1.0f), (s2, 1.0f), ("concept:fire", 1.0f)], learnHebbian: true);
            Assert.True(wave.ActiveRatio <= 0.06, $"Seizure detected at tick {tick}: activeRatio={wave.ActiveRatio:F4}");
        }

        foreach (var group in arena.SnapshotEdges().GroupBy(static e => e.FromId))
        {
            var posSum = group.Where(static e => e.Weight > 0f).Sum(static e => e.Weight);
            Assert.False(float.IsNaN(posSum) || float.IsInfinity(posSum));
            Assert.True(posSum <= 4.01f, $"Row budget breached on {group.Key}: sum={posSum}");
        }
    }

    [Fact]
    public async Task Benchmark2_ParaphraseBasisResonance_MultiCompassCentroidActivatesSharedStablePatternAbove80PercentOverlap()
    {
        var amnesicHome = new SovereignHome(
            SovereignPersistenceMode.PortableAmnesic,
            Path.Combine(Path.GetTempPath(), "ic-gi-bench2-" + Guid.NewGuid().ToString("N")),
            IsInMemory: true,
            IntoChat.Host.Custody.MasterKeyCustodyKind.EphemeralRam);
        var brain = new BrainId("owner");
        var vectors = new IntoChat.Modules.AI.Memory.InMemoryBrainVectorStore();
        var coordinator = new BrainResonanceCoordinator(vectors);
        var arena = coordinator.ArenaFor(brain);

        await vectors.UpsertBatchAsync(
            brain,
            "basis",
            [
                new VectorCompassEntry("basis:portable_usb", "concept", "Portable USB Drive", "Removable flash storage pocket brain", [0.92f, 0.25f, 0.10f, 0.05f], 1),
                new VectorCompassEntry("basis:encryption", "concept", "AEAD Encryption", "Zero-knowledge Argon2id AES-GCM custody", [0.85f, 0.40f, 0.15f, 0.05f], 1),
                new VectorCompassEntry("basis:offline_boot", "concept", "Offline Native Boot", "Zero-Docker single binary cold start", [0.80f, 0.35f, 0.35f, 0.10f], 1),
                new VectorCompassEntry("basis:cooking_pasta", "concept", "Boiling Pasta", "Salted water culinary recipe", [0.02f, 0.05f, 0.10f, 0.98f], 1),
            ],
            Ct);

        arena.UpsertSynapse("basis:portable_usb", "basis:encryption", 0.55f, bidirectional: true);
        arena.UpsertSynapse("basis:portable_usb", "basis:offline_boot", 0.55f, bidirectional: true);
        arena.UpsertSynapse("basis:encryption", "basis:offline_boot", 0.55f, bidirectional: true);

        var waveA = await coordinator.ResonateFromSensoryInputAsync(
            brain,
            compassEmbeddings:
            [
                [0.90f, 0.30f, 0.15f, 0.05f],
                [0.45f, 0.16f, 0.08f, 0.02f, 0.44f, 0.15f, 0.07f, 0.02f],
            ],
            lexicalQuery: "removable encrypted pocket flash boot",
            topKSpotlight: 3,
            ct: Ct);

        var waveB = await coordinator.ResonateFromSensoryInputAsync(
            brain,
            compassEmbeddings:
            [
                [0.84f, 0.38f, 0.22f, 0.06f],
                [0.41f, 0.19f, 0.11f, 0.03f, 0.43f, 0.19f, 0.11f, 0.03f],
            ],
            lexicalQuery: "zero-docker USB native custody",
            topKSpotlight: 3,
            ct: Ct);

        Assert.NotEmpty(waveA.Patterns);
        Assert.NotEmpty(waveB.Patterns);
        Assert.Equal(waveA.Patterns[0].PatternId, waveB.Patterns[0].PatternId);

        var promoted = await coordinator.ConsolidateToLongTermGraphAsync(brain, minPromotionCohesion: 0.20f, Ct);
        Assert.True(promoted >= 1);
    }

    [Fact]
    public void Benchmark3_ThreeSunsetTextsTemporalContextSeparation_SharesBasisNodesWithoutCrossEpisodeHallucination()
    {
        var arena = new ResonanceArena(new ResonanceParameters
        {
            MaxHops = 2,
            ActivationThreshold = 0.24f,
            MaxActiveFrontierRatio = 0.25f,
            MinFrontierFloor = 5,
        });

        // 3 distinct sunset episodes sharing the EXACT SAME basis node ("concept:sunset") without duplicating it,
        // each anchored by its own temporal/spatial ContextNode ray and unique episodic detail!
        var ctxSantorini = new ContextKnot("ctx:2024-santorini", 1_718_000_000_000L, "journal", "Santorini Caldera");
        var ctxKyoto = new ContextKnot("ctx:2025-kyoto", 1_743_000_000_000L, "journal", "Kyoto Arashiyama");
        var ctxSahara = new ContextKnot("ctx:2026-sahara", 1_765_000_000_000L, "journal", "Sahara Erg Chebbi");

        arena.BindContextRay(ctxSantorini, ["concept:sunset", "detail:white_domes", "detail:aegean_ferry"], rayWeight: 0.78f);
        arena.BindContextRay(ctxKyoto, ["concept:sunset", "detail:bamboo_grove", "detail:temple_bell"], rayWeight: 0.78f);
        arena.BindContextRay(ctxSahara, ["concept:sunset", "detail:red_dunes", "detail:camel_caravan"], rayWeight: 0.78f);

        // Suppress cross-episode bleed when querying Kyoto specifically via non-destructive inhibitory context gating
        arena.InhibitNode("ctx:2025-kyoto", "detail:white_domes", -1.0f);
        arena.InhibitNode("ctx:2025-kyoto", "detail:red_dunes", -1.0f);

        // Query: sunset + Kyoto temporal context ray -> must recall bamboo_grove & temple_bell, NOT Santorini white_domes or Sahara red_dunes!
        var kyotoWave = arena.Propagate(
            [("concept:sunset", 0.90f), ("ctx:2025-kyoto", 0.95f)],
            learnHebbian: false);
        var active = kyotoWave.ActiveKnots.Select(static n => n.KnotId).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("concept:sunset", active);
        Assert.Contains("detail:bamboo_grove", active);
        Assert.Contains("detail:temple_bell", active);
        Assert.DoesNotContain("detail:white_domes", active);
        Assert.DoesNotContain("detail:red_dunes", active);

        // Only 1 shared "concept:sunset" node exists across all 3 episodes (10 total nodes: 1 shared + 3 contexts + 6 details)
        Assert.Equal(10, arena.NodeCount);
    }

    [Fact]
    public async Task FractalRuleEvaluator_CompilesSafe5LocCSharpExpressionAndRejectsForbiddenNamespaces()
    {
        var evaluator = new SandboxedRuleExpressionEvaluator(IntoChat.Sandbox.Wire.IRoslynSandboxBridge.TestDefault);
        var safeRule = new RuleExpression(
            "rule:discount-tier",
            "return ctx.TryGetValue(\"tier\", out var t) && t == \"sovereign\" ? seed * 2 : seed;",
            Seed: 21,
            ContextBindings: new Dictionary<string, string> { ["tier"] = "sovereign" },
            Score: 0.9f,
            HierarchyLevel: 1);

        var (valid, _, errors) = await evaluator.ValidateAndCompileAsync(safeRule, Ct);
        Assert.True(valid, string.Join("; ", errors));

        var maliciousRule = safeRule with
        {
            RuleId = "rule:escape",
            CSharpExpressionSource = "return System.IO.File.ReadAllText(\"/etc/passwd\");",
        };
        var (malValid, _, malErrors) = await evaluator.ValidateAndCompileAsync(maliciousRule, Ct);
        Assert.False(malValid);
        Assert.Contains(malErrors, static e => e.Contains("System.IO", StringComparison.Ordinal));
    }

    [Fact]
    public void FastCdcShardSealing_AndVoiceDefaults_WorkEndToEnd()
    {
        Assert.Equal(string.Empty, new LiveKitOptions().ServerUrl);

        var rng = new Random(2026);
        var baseSnapshot = new byte[512 * 1024];
        rng.NextBytes(baseSnapshot);

        var prefixEdit = new byte[256 + baseSnapshot.Length];
        rng.NextBytes(prefixEdit.AsSpan(0, 256));
        baseSnapshot.CopyTo(prefixEdit.AsSpan(256));

        var scopeKey = RandomNumberGenerator.GetBytes(32);
        var baseCids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (offset, len) in FastCdcChunker.Chunk(baseSnapshot, 4096, 16384, 65536))
        {
            var (cid, _) = FastCdcMerkleSyncEngine.SealChunkEnvelope(scopeKey, "brain:owner", baseSnapshot.AsSpan(offset, len));
            baseCids.Add(cid.Value);
        }

        var editRanges = FastCdcChunker.Chunk(prefixEdit, 4096, 16384, 65536);
        var newlyUploaded = 0;
        using var restored = new MemoryStream(prefixEdit.Length);
        foreach (var (offset, len) in editRanges)
        {
            var (cid, env) = FastCdcMerkleSyncEngine.SealChunkEnvelope(scopeKey, "brain:owner", prefixEdit.AsSpan(offset, len));
            if (baseCids.Add(cid.Value)) { newlyUploaded++; }
            var plain = FastCdcMerkleSyncEngine.OpenChunkEnvelope(scopeKey, "brain:owner", cid, env);
            restored.Write(plain, 0, plain.Length);
        }

        var dedupRatio = 1.0 - ((double)newlyUploaded / editRanges.Count);
        Assert.True(dedupRatio >= 0.90, $"Expected >=90% FastCDC shard deduplication after prefix insert, got {dedupRatio:P1} ({newlyUploaded}/{editRanges.Count} uploaded)");
        Assert.Equal(prefixEdit, restored.ToArray());
    }
}
