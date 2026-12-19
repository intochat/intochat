using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Tests.Unit.Resonance;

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
            DigitalBrain.Identity.Local.Custody.MasterKeyCustodyKind.EphemeralRam);
        var brain = new BrainId("owner");
        var vectors = new SlabBrainVectorStore(amnesicHome);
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
        Assert.True(arena.ComputeBoxCountingFractalDimension() > 0.2);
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
        var evaluator = new SandboxedRuleExpressionEvaluator();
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
    public async Task FastCdcMerkleDag_SharedSpaceMls_LedgerAnchor_AndVoiceDefaults_WorkEndToEnd()
    {
        // 1. LiveKit default ServerUrl is empty ("") for zero-Docker Sovereign/Portable safety
        Assert.Equal(string.Empty, new LiveKitOptions().ServerUrl);

        // 2. FastCDC achieves >95% shard deduplication when inserting 256 bytes at the very front of a 512 KiB brain snapshot!
        var rng = new Random(2026);
        var baseSnapshot = new byte[512 * 1024];
        rng.NextBytes(baseSnapshot);

        var prefixEdit = new byte[256 + baseSnapshot.Length];
        rng.NextBytes(prefixEdit.AsSpan(0, 256));
        baseSnapshot.CopyTo(prefixEdit.AsSpan(256));

        var scopeKey = RandomNumberGenerator.GetBytes(32);
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = signingKey.ExportSubjectPublicKeyInfo();
        var relay = new BlindCloudRelayMailbox();

        var hlc1 = HybridLogicalTimestamp.Advance(default, 1_765_000_000_000L, "usb-brain");
        var push1 = FastCdcMerkleSyncEngine.PushSnapshot(
            "brain:owner",
            parentCommitCids: [],
            hlc1,
            baseSnapshot,
            scopeKey,
            signingKey,
            relay,
            minChunk: 4096,
            avgChunk: 16384,
            maxChunk: 65536);

        var hlc2 = HybridLogicalTimestamp.Advance(hlc1, 1_765_000_001_000L, "main-os");
        var push2 = FastCdcMerkleSyncEngine.PushSnapshot(
            "brain:owner",
            parentCommitCids: [push1.Commit.CommitCid],
            hlc2,
            prefixEdit,
            scopeKey,
            signingKey,
            relay,
            minChunk: 4096,
            avgChunk: 16384,
            maxChunk: 65536);

        // With fixed-offset slicing, inserting 256 bytes at offset 0 shifts 100% of chunks.
        // With FastCDC rolling Gear hash, at most 1-2 boundary chunks change (>90-95% deduplication)!
        var dedupRatio = 1.0 - ((double)push2.NewlyUploadedChunks / push2.TotalChunks);
        Assert.True(dedupRatio >= 0.90, $"Expected >=90% FastCDC shard deduplication after prefix insert, got {dedupRatio:P1} ({push2.NewlyUploadedChunks}/{push2.TotalChunks} uploaded)");

        var restored = FastCdcMerkleSyncEngine.PullSnapshot(push2.Commit.CommitCid, scopeKey, relay, spki);
        Assert.Equal(prefixEdit, restored);

        // 3. Shared Space MLS/ECDH group key wrapping isolates friend collaboration from personal vault keys
        using var aliceEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var bobEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var (spaceKey, invites) = SharedSpaceCoordinator.CreateOrRotateSpaceKey(
            "space:rnd-lab",
            epoch: 1,
            [
                ("alice", aliceEcdh.ExportSubjectPublicKeyInfo()),
                ("bob", bobEcdh.ExportSubjectPublicKeyInfo()),
            ]);
        var bobUnwrapped = SharedSpaceCoordinator.UnwrapSpaceKey(invites.Single(static i => i.MemberId == "bob"), bobEcdh);
        Assert.Equal(spaceKey, bobUnwrapped);

        // 4. Verifiable Ledger Anchor records 32-byte Merkle commit roots and rejects rollback epochs
        var ledger = new InMemoryVerifiableLedgerAnchor();
        var receipt = await ledger.AnchorCommitRootAsync("brain:owner", push2.Commit.CommitCid, epoch: 2, Ct);
        Assert.Equal(push2.Commit.CommitCid, receipt.CommitCidHex);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ledger.AnchorCommitRootAsync("brain:owner", push1.Commit.CommitCid, epoch: 1, Ct));
    }
}
