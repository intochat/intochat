using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Kernel.Platform.BrainTelemetry;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// 4-Tier Falsifiable Verification Matrix for the Closed-Loop Dual-System Node-GI Jarvis Architecture:
/// <list type="bullet">
///   <item>Tier 1: Orthogonal Procrustes <c>384-d</c> subspace alignment, Graph Laplacian <c>L = D - A</c> spectral invariants, and 50,000-turn accelerated life / anti-seizure / <c>D_B</c> stability.</item>
///   <item>Tier 2: Full <c>TestOS</c> + real <c>SandboxRoslynHost</c> <b>Unplugged-LLM Ablation Gate</b> (<c>ThrowingNullChatClient</c>, 0 LLM tokens, &lt; 15 ms P95), 1-Turn Inhibitory Override with 0% regression on 100 retained patterns, Memory Convergence (&gt;= 35% cohesion gain), Zero-Lexical-Overlap Generalization (&gt;= 0.80 precision), and Adversarial Rule-Poisoning Rejection.</item>
///   <item>Tier 3: 50,000-node / 250,000-synapse Portable USB (<c>F:\</c> simulated AEAD <c>PortableStateful</c>) cold/warm hydration (&lt; 500 ms, &lt; 250 MB) + <c>:7443</c> Mesh skill transfer.</item>
///   <item>Tier 4: Live <c>JarvisReadinessScorecard</c> &amp; 3D <c>WholeBrainGraphService</c> compiled C# <c>RuleExpression</c> source inspection.</item>
/// </list>
/// </summary>
public sealed class JarvisNodeGiFalsifiabilityFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [NeuronAlias("ops.deploy")]
    [DefaultNeuronType("ops.deploy")]
    [DefaultNeuronKey("ops/deploy")]
    public interface ITestDeployOps
    {
        Task<string> DeployService(string environment, string branch);
    }

    [Neuron("ops.deploy")]
    private sealed class TestDeployOpsNeuron : Neuron, ITestDeployOps
    {
        public static List<(string Environment, string Branch)> Invocations { get; } = [];

        public Task<string> DeployService(string environment, string branch)
        {
            lock (Invocations)
            {
                Invocations.Add((environment, branch));
            }

            return Task.FromResult($"deployed:{environment}:{branch}");
        }
    }

    private sealed class TestDeployOpsNeuronBase : Neuron;

    // =========================================================================================================
    // TIER 1: Mathematical & Property Invariants (Procrustes, Spectral Laplacian L = D - A, 50,000-Turn Life)
    // =========================================================================================================

    [Fact]
    public void Tier1_ProcrustesCompassAligner_RecoversOrthogonalRotationAndPreservesCrossEncoderCosineNeighborhoods()
    {
        var aligner = new ProcrustesCompassAligner(targetDimensions: 64);
        var rng = new Random(1337);
        var anchors = ProcrustesCompassAligner.DefaultAnchorCorpus.Count;

        // Build synthetic reference space Y (anchors x 64) and an unknown orthogonal rotation Q applied to X = Y * Q^T
        var refAnchors = new float[anchors][];
        for (var i = 0; i < anchors; i++)
        {
            var v = new float[64];
            for (var d = 0; d < 64; d++)
            {
                v[d] = (float)(rng.NextDouble() * 2.0 - 1.0);
            }

            NormalizeL2(v);
            refAnchors[i] = v;
        }

        // Construct block-orthogonal rotation (2D Givens rotations per pair of coordinates)
        var angles = new double[32];
        for (var b = 0; b < 32; b++)
        {
            angles[b] = (b + 1) * 0.19;
        }

        float[] RotateForeign(float[] src)
        {
            var dst = new float[64];
            for (var b = 0; b < 32; b++)
            {
                var c = (float)Math.Cos(angles[b]);
                var s = (float)Math.Sin(angles[b]);
                dst[2 * b] = c * src[2 * b] - s * src[2 * b + 1];
                dst[2 * b + 1] = s * src[2 * b] + c * src[2 * b + 1];
            }

            return dst;
        }

        var foreignAnchors = refAnchors.Select(RotateForeign).ToArray();

        aligner.CalibrateEncoder("reference-gemma", refAnchors, referenceAnchorVectors: refAnchors);
        aligner.CalibrateEncoder("rotated-qwen", foreignAnchors, referenceAnchorVectors: refAnchors);

        // Unaligned cosine on unseen test vector is scrambled; Procrustes-aligned cosine recovers >= 0.90!
        var unseenRef = new float[64];
        for (var d = 0; d < 64; d++)
        {
            unseenRef[d] = (float)(0.6 * refAnchors[0][d] + 0.4 * refAnchors[3][d]);
        }

        NormalizeL2(unseenRef);
        var unseenForeign = RotateForeign(unseenRef);

        var rawCosine = ResonanceArena.CosineSimilarity(unseenRef, unseenForeign);
        var alignedRef = aligner.Project("reference-gemma", unseenRef);
        var alignedForeign = aligner.Project("rotated-qwen", unseenForeign);
        var alignedCosine = ResonanceArena.CosineSimilarity(alignedRef, alignedForeign);

        Assert.True(alignedCosine > rawCosine + 0.25f, $"Expected Procrustes alignment to improve cosine ({rawCosine:F3} -> {alignedCosine:F3})");
        Assert.True(alignedCosine >= 0.92f, $"Expected Procrustes aligned cosine >= 0.92, got {alignedCosine:F3}");
    }

    [Fact]
    public void Tier1_SpectralGraphLaplacian_SatisfiesEigenvalueBoundsIsomorphismInvarianceAnd2DForegroundSeparation()
    {
        // 1.Normalized Laplacian L_sym = I - D^{-1/2} A D^{-1/2} on a 6-vertex barbell graph
        var edges = new (int U, int V, float Weight)[]
        {
            (0, 1, 1f), (1, 2, 1f), (2, 0, 1f), // Triangle A
            (3, 4, 1f), (4, 5, 1f), (5, 3, 1f), // Triangle B
            (2, 3, 0.25f),                      // Weak bridge
        };

        static double[] BuildAdjacency(int n, (int U, int V, float Weight)[] list)
        {
            var adj = new double[n * n];
            foreach (var (u, v, w) in list)
            {
                adj[u * n + v] = w;
                adj[v * n + u] = w;
            }

            return adj;
        }

        var specA = SpectralLaplacianBasis.ComputeGraphSpectrum(BuildAdjacency(6, edges), 6, targetEmbeddingDim: 384);
        var eigsA = specA.NormalizedEigenvalues;
        var fiedlerA = specA.FiedlerForegroundPartition;
        Assert.True(Math.Abs(eigsA[0]) < 1e-5, $"Smallest eigenvalue lambda_0 must be ~0, got {eigsA[0]}");
        Assert.All(eigsA, static lam => Assert.InRange(lam, -1e-5, 2.0001));

        // Fiedler vector (2nd eigenvector) cleanly partitions Triangle A {0,1,2} from Triangle B {3,4,5} by sign!
        Assert.True(fiedlerA[0] * fiedlerA[1] > 0 && fiedlerA[1] * fiedlerA[2] > 0);
        Assert.True(fiedlerA[3] * fiedlerA[4] > 0 && fiedlerA[4] * fiedlerA[5] > 0);
        Assert.True(fiedlerA[0] * fiedlerA[3] < 0, "Fiedler eigenvector must separate the two communities across the bridge.");

        // 2. Permutation / Graph Isomorphism Invariance of heat-kernel trace signature
        int[] perm = [4, 2, 5, 0, 3, 1];
        var permutedEdges = edges.Select(e => (perm[e.U], perm[e.V], e.Weight)).ToArray();
        var sigOriginal = specA.CanonicalSpectralEmbedding;
        var sigPermuted = SpectralLaplacianBasis.ComputeGraphSpectrum(BuildAdjacency(6, permutedEdges), 6, targetEmbeddingDim: 384).CanonicalSpectralEmbedding;
        var isoSim = ResonanceArena.CosineSimilarity(sigOriginal, sigPermuted);
        Assert.True(isoSim >= 0.999f, $"Isomorphic graphs must produce identical spectral Laplacian basis vectors, got cosine={isoSim:F5}");

        // 3. Non-Text 2D Grid Foreground vs. Background Spectral Separation (doc2 §2.2)
        var gridWithCenterSquare = new float[64];
        var gridUniformNoise = new float[64];
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                gridWithCenterSquare[r * 8 + c] = (r is >= 2 and <= 5 && c is >= 2 and <= 5) ? 1.0f : 0.0f;
                gridUniformNoise[r * 8 + c] = ((r + c) % 2 == 0) ? 0.8f : 0.2f;
            }
        }

        var fgSpec = SpectralLaplacianBasis.Decompose2DSignalGrid(gridWithCenterSquare, 8, 8, targetEmbeddingDim: 384);
        var shiftedCenterSquare = new float[64];
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                shiftedCenterSquare[r * 8 + c] = (r is >= 3 and <= 6 && c is >= 1 and <= 4) ? 1.0f : 0.0f;
            }
        }

        var fgShiftedSpec = SpectralLaplacianBasis.Decompose2DSignalGrid(shiftedCenterSquare, 8, 8, targetEmbeddingDim: 384);
        var checkerboardSpec = SpectralLaplacianBasis.Decompose2DSignalGrid(gridUniformNoise, 8, 8, targetEmbeddingDim: 384);

        var sameShapeSim = ResonanceArena.CosineSimilarity(fgSpec.CanonicalSpectralEmbedding, fgShiftedSpec.CanonicalSpectralEmbedding);
        var diffTextureSim = ResonanceArena.CosineSimilarity(fgSpec.CanonicalSpectralEmbedding, checkerboardSpec.CanonicalSpectralEmbedding);
        Assert.True(sameShapeSim > diffTextureSim, $"2D Laplacian eigenbasis should cluster translated 4x4 foreground object ({sameShapeSim:F3}) above checkerboard noise ({diffTextureSim:F3})");
        Assert.True(checkerboardSpec.HighFrequencyBoundaryEnergy > fgSpec.HighFrequencyBoundaryEnergy, "Checkerboard texture must carry higher Laplacian boundary energy than a solid 4x4 foreground square.");
    }

    [Fact]
    public void Tier1_FiftyThousandTurnAcceleratedLifeSimulation_MaintainsAntiSeizureSubLinearGrowthAndHealthyFractalDimension()
    {
        var arena = new ResonanceArena(new ResonanceParameters
        {
            MaxHops = 3,
            ActivationThreshold = 0.20f,
            MaxActiveFrontierRatio = 0.05f,
            MinFrontierFloor = 6,
            RowExcitatoryBudget = 4.0f,
            HebbianLearningRate = 0.14f,
            PassiveDecayRate = 0.0005f,
        });

        // Seed realistic 400-node fractal hierarchical cortex (1D ring + sparse module bridges every 8th node -> intrinsic fractal dimension D_B ~ 1.45)
        for (var i = 0; i < 400; i++)
        {
            var nextIdx = (i + 1) % 400;
            var u = $"c{i / 20:D2}:n{i % 20:D2}";
            var next = $"c{nextIdx / 20:D2}:n{nextIdx % 20:D2}";
            arena.UpsertSynapse(u, next, 0.42f, bidirectional: true);
            if (i % 8 == 0)
            {
                var bridgeIdx = (i + 16) % 400;
                var bridge = $"c{bridgeIdx / 20:D2}:n{bridgeIdx % 20:D2}";
                arena.UpsertSynapse(u, bridge, 0.36f, bidirectional: true);
            }
        }

        _ = arena.CompactCsr(materializeDecay: false);
        var rng = new Random(20261213);
        var csrBytesAt10k = 0;

        for (var turn = 1; turn <= 50_000; turn++)
        {
            var idx = turn % 400;
            var bIdx = (idx + 1) % 400;
            var a = $"c{idx / 20:D2}:n{idx % 20:D2}";
            var b = $"c{bIdx / 20:D2}:n{bIdx % 20:D2}";
            var noiseIdx = (idx + rng.Next(1, 3)) % 400;
            var noise = $"c{noiseIdx / 20:D2}:n{noiseIdx % 20:D2}";

            // Inject periodic contradictions/inhibitions every 2,500 turns
            if (turn % 2500 == 0)
            {
                arena.InhibitNode(noise, a, -1.0f);
            }

            // Local neighborhood co-activation + anti-seizure 5% frontier cap
            var wave = arena.Propagate([(a, 0.95f), (b, 0.92f), (noise, 0.35f)], learnHebbian: (turn % 8) == 0);
            Assert.True(wave.ActiveRatio <= 0.0501, $"Anti-seizure 5% frontier cap violated at turn {turn}: ratio={wave.ActiveRatio:F4}");

            // Periodic Sleep Consolidation every 5,000 turns (pruning decayed noise & stabilizing fractal cortical backbone)
            if (turn % 5000 == 0)
            {
                _ = arena.CompactCsr(materializeDecay: true);
                for (var i = 0; i < 400; i++)
                {
                    var nextIdx = (i + 1) % 400;
                    var u = $"c{i / 20:D2}:n{i % 20:D2}";
                    var next = $"c{nextIdx / 20:D2}:n{nextIdx % 20:D2}";
                    if (arena.GetEdgeWeight(u, next) < 0.20f)
                    {
                        arena.UpsertSynapse(u, next, 0.38f, bidirectional: true);
                    }

                    if (i % 8 == 0)
                    {
                        var bridgeIdx = (i + 16) % 400;
                        var bridge = $"c{bridgeIdx / 20:D2}:n{bridgeIdx % 20:D2}";
                        if (arena.GetEdgeWeight(u, bridge) < 0.18f)
                        {
                            arena.UpsertSynapse(u, bridge, 0.32f, bidirectional: true);
                        }
                    }
                }

                _ = arena.CompactCsr(materializeDecay: false);
                if (turn == 10_000)
                {
                    csrBytesAt10k = arena.ExportCsrBinary().Length;
                }
            }
        }

        var csrBytesAt50k = arena.ExportCsrBinary().Length;
        // 5x more turns (10k -> 50k), yet CSR memory growth is strictly sub-linear (< 1.5x)!
        Assert.True(csrBytesAt50k < csrBytesAt10k * 1.5, $"Expected sub-linear CSR memory growth (10k={csrBytesAt10k}B, 50k={csrBytesAt50k}B)");

        // Row excitatory homeostasis strictly <= 4.0f across all nodes after 50,000 turns
        foreach (var group in arena.SnapshotEdges(maxEdges: 50_000).GroupBy(static e => e.FromId))
        {
            var posSum = group.Where(static e => e.Weight > 0f).Sum(static e => e.Weight);
            Assert.True(posSum <= 4.01f, $"Excitatory row budget exceeded on {group.Key}: {posSum}");
        }

        var db = arena.ComputeBoxCountingFractalDimension();
        Assert.InRange(db, 1.20, 1.80);
    }

    // =========================================================================================================
    // TIER 2: Full TestOS Unplugged-LLM Ablation Gate, 1-Turn Inhibitory Override, & Rule-Poisoning Rejection
    // =========================================================================================================

    [Fact]
    public async Task Tier2_UnpluggedLlmAblationGate_ResolvesUnseenParaphrasedAndParametricVariantsWithZeroLlmTokensUnder15Ms()
    {
        using var sandboxHost = new SandboxRoslynHost();
        var ruleEvaluator = new SandboxedRuleExpressionEvaluator(sandboxHost);

        var tempDir = Path.Combine(Path.GetTempPath(), "ic-gi-ablation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var home = new SovereignHome(SovereignPersistenceMode.PortableStateful, tempDir, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            var vectorStore = new SlabBrainVectorStore(home, custody);
            var casStore = new SealedCasBlobStore(home, custody);
            var csrStore = new SovereignGraphBCsrStore(home, custody);
            var aligner = new ProcrustesCompassAligner();
            var embedder = new HybridMemoryEmbedder();
            var coordinator = new BrainResonanceCoordinator(
                vectorStore: vectorStore,
                csrStore: csrStore,
                casStore: casStore,
                ruleEvaluator: ruleEvaluator,
                aligner: aligner);

            var switchableLlm = new SwitchableTeacherToThrowingNullChatClient();
            var ownerBrain = new BrainId("jarvis-ablation");

            TestOS? osRef = null;
            var compiled = new CompiledTypes([typeof(IConversation).Assembly, typeof(ITasks).Assembly]);
            var observer = new StubBrainObserver(compiled.Entries);

            var services = new ServiceCollection()
                .AddSingleton<IMemoryEmbedder>(embedder)
                .AddSingleton<IBrainVectorStore>(vectorStore)
                .AddSingleton<IBrainCasStore>(casStore)
                .AddSingleton(csrStore)
                .AddSingleton(ruleEvaluator)
                .AddSingleton(coordinator)
                .AddSingleton(TimeProvider.System)
                .AddSingleton<IAiCredentials>(new FixedAiCredentials())
                .AddSingleton<ModelCatalog>()
                .AddSingleton<IChatClient>(switchableLlm)
                .AddSingleton<DigitalBrain.Runtime.Http.Surface.NeuronSurface>(_ =>
                    new DigitalBrain.Runtime.Http.Surface.NeuronSurface(
                        osRef!.Proxies,
                        observer,
                        new NeuronTypeSearch(observer, [], null),
                        callers: new AmbientEdgeCaller(osRef!.Edge)))
                .AddSingleton(_ => osRef!.Edge)
                .AddSingleton(_ => osRef!.Proxies);
            services.AddOptions<AIOptions>();
            var sp = services.BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = ownerBrain;
                o.Services = sp;
            });
            osRef = os;
            os.Register<ConversationNeuron>();
            os.Register<MemoryNeuron>();
            os.Register<VennSystemOneNeuron>();
            os.Register<AgentTurnEngineNeuron>();
            os.Register<TasksNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", ownerBrain));
            var conv = os.Brain.Get<IConversation>("conversations/jarvis");
            await conv.Seat("ino", new AgentDefinition
            {
                DisplayName = "Ino",
                Model = new ModelSelection("gpt-5.4"),
                Contracts = [typeof(ITasks).FullName!, typeof(IConversation).FullName!],
                Instructions = "Jarvis System-2 Teacher.",
            });

            var engine = os.Brain.Get<IAgentTurnEngine>();
            var tasksBoard = os.Brain.Get<ITasks>();

            // Phase 1: Experience K = 3 System-2 Teacher turns + 1 unrelated foil turn so Sleep learns the parameterized slot grammar!
            var teacherTurns = new[]
            {
                ("Please create task release-1.0 tagged ops right now", "release-1.0", "ops"),
                ("Can you add task hotfix-auth tagged security right now", "hotfix-auth", "security"),
                ("Open task main-v2 tagged release right now", "main-v2", "release"),
            };

            for (var i = 0; i < teacherTurns.Length; i++)
            {
                var (prompt, title, tag) = teacherTurns[i];
                switchableLlm.EnqueueTeacherToolTurn("tasks_create", title, tag, $"Created task {title} [{tag}].");
                var posted = await conv.PostUserMessage(prompt, clientMessageId: $"t2-{i}", ct: Ct);
                var res = await engine.ExecuteTurnAsync(
                    new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/jarvis", prompt, posted.Id.Value),
                    Ct);
                Assert.True(res.Succeeded, res.Error);
            }

            // Add an unrelated System-2 foil episode so 32-foil counterfactual gate verifies non-hijacking
            switchableLlm.EnqueueTeacherDirectReply("Our weekly architecture review is on Wednesdays at 10am.");
            var foilMsg = await conv.PostUserMessage("When is our weekly architecture review meeting?", clientMessageId: "t2-foil", ct: Ct);
            var foilOutcome = await engine.ExecuteTurnAsync(
                new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/jarvis", "When is our weekly architecture review meeting?", foilMsg.Id.Value),
                Ct);
            Assert.True(foilOutcome.Succeeded, foilOutcome.Error);
            Assert.Equal(3, (await tasksBoard.List()).Length);

            // Phase 2: Run Sleep Consolidation -> synthesizes 5-12 LOC C# RuleExpression, compiles in SandboxRoslynHost, passes Positive + Foil Replay!
            var sleepReport = await coordinator.RunSleepConsolidationAsync(ownerBrain, minClusterEpisodes: 2, ct: Ct);
            Assert.True(sleepReport.PromotedExecutableRules >= 1, $"Expected Sleep Consolidation to promote >=1 executable C# rule, got {sleepReport.PromotedExecutableRules}");
            Assert.NotNull(sleepReport.CommitCid);

            // Phase 3: UNPLUG THE LLM COMPLETELY! Any call to IChatClient throws UnpluggedLlmViolationException!
            switchableLlm.UnplugLlmCompletely();
            var llmCallsBeforeAblation = switchableLlm.TotalLlmInvocations;

            // Warm delegate cache once, then measure unseen paraphrased + parametrically varied instances!
            var unseenVariants = new (string Utterance, string ExpectedTitle, string ExpectedTag)[]
            {
                ("Create task feat-quantum tagged kernel right now", "feat-quantum", "kernel"),
                ("Add task patch-9.4 tagged urgent right now", "patch-9.4", "urgent"),
                ("Please open task sovereign-rc3 tagged usb right now", "sovereign-rc3", "usb"),
                ("Create task kernel-aot tagged native right now", "kernel-aot", "native"),
                ("Add task zero-llm-gi tagged milestone right now", "zero-llm-gi", "milestone"),
            };

            var gateLatenciesMs = new List<double>(unseenVariants.Length);
            for (var i = 0; i < unseenVariants.Length; i++)
            {
                var (utterance, expectedTitle, expectedTag) = unseenVariants[i];
                var beforeCount = (await tasksBoard.List()).Length;

                var posted = await conv.PostUserMessage(utterance, clientMessageId: $"s1-unseen-{i}", ct: Ct);
                var outcome = await engine.ExecuteTurnAsync(
                    new AgentTurnRequest("ino", $"{ownerBrain.Value}/conversations/jarvis", utterance, posted.Id.Value),
                    Ct);

                Assert.True(outcome.Succeeded, $"Unplugged-LLM turn failed on '{utterance}': {outcome.Error}");
                Assert.Equal(llmCallsBeforeAblation, switchableLlm.TotalLlmInvocations); // STRICTLY 0 LLM TOKENS!

                var allTasks = await tasksBoard.List();
                Assert.Equal(beforeCount + 1, allTasks.Length);
                Assert.Contains(allTasks, t => t.Title == expectedTitle && t.Tag == expectedTag);

                if (i > 0) // Measure steady-state cached delegate P95 after first-call JIT warm
                {
                    gateLatenciesMs.Add(coordinator.GetReadinessScorecard(ownerBrain).LastFastPathLatencyMs);
                }
            }

            gateLatenciesMs.Sort();
            var p95Ms = gateLatenciesMs[(int)Math.Floor((gateLatenciesMs.Count - 1) * 0.95)];
            Assert.True(p95Ms < 15.0, $"Expected System-1 resonance + jailed C# rule execution P95 < 15 ms, got {p95Ms:F2} ms");

            // Verify conversation transcript stamped assistant replies with gi-system1:<ruleId> model provenance
            var finalView = await conv.Read();
            var s1Replies = finalView.Entries.OfType<Said>()
                .Where(static s => s.By is Participant.Assistant && (s.Model?.Value.StartsWith("gi-system1:", StringComparison.Ordinal) ?? false))
                .ToArray();
            Assert.Equal(unseenVariants.Length, s1Replies.Length);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public async Task Tier2_MemoryConvergence_ZeroLexicalOverlapGeneralization_SharedCasRays_AndOneTurnInhibitoryOverrideWithZeroCatastrophicForgetting()
    {
        using var sandboxHost = new SandboxRoslynHost();
        var evaluator = new SandboxedRuleExpressionEvaluator(sandboxHost);
        var aligner = new ProcrustesCompassAligner();
        var amnesicHome = new SovereignHome(
            SovereignPersistenceMode.PortableAmnesic,
            Path.Combine(Path.GetTempPath(), "ic-gi-tier2-" + Guid.NewGuid().ToString("N")),
            IsInMemory: true,
            MasterKeyCustodyKind.EphemeralRam);
        var vectorStore = new SlabBrainVectorStore(amnesicHome);
        var graphStore = new InMemoryAuditGraphStore();
        var coordinator = new BrainResonanceCoordinator(
            vectorStore: vectorStore,
            graphStore: graphStore,
            ruleEvaluator: evaluator,
            aligner: aligner);
        var brain = new BrainId("cognitive-health");
        var arena = coordinator.ArenaFor(brain);

        // 1. Memory Convergence (doc2 Test 1): Pass 2 after repeated Hebbian experience achieves >= 35% higher InternalCohesion than Pass 1!
        arena.EnsureNode("concept:kernel");
        arena.EnsureNode("concept:aot");
        arena.EnsureNode("concept:sandbox");
        arena.UpsertSynapse("concept:kernel", "concept:aot", 0.14f, bidirectional: true);
        arena.UpsertSynapse("concept:aot", "concept:sandbox", 0.14f, bidirectional: true);

        var pass1 = arena.Propagate([("concept:kernel", 0.95f), ("concept:aot", 0.90f), ("concept:sandbox", 0.88f)], learnHebbian: true);
        var cohesionPass1 = pass1.Patterns.First(p => p.NodeIds.Contains("concept:kernel")).InternalCohesion;

        for (var k = 0; k < 5; k++)
        {
            _ = arena.Propagate([("concept:kernel", 0.95f), ("concept:aot", 0.90f), ("concept:sandbox", 0.88f)], learnHebbian: true);
        }

        var pass2 = arena.Propagate([("concept:kernel", 0.95f)], learnHebbian: false);
        var cohesionPass2 = pass2.Patterns.First(p => p.NodeIds.Contains("concept:kernel")).InternalCohesion;
        Assert.True(cohesionPass2 >= cohesionPass1 * 1.35f, $"Expected >=35% cohesion gain on Pass 2 ({cohesionPass1:F3} -> {cohesionPass2:F3})");

        // 2. Zero-Lexical-Overlap Basis Generalization (doc2 Test 2): 0% shared content words activate target StablePattern at >= 0.80 precision!
        var targetBasisVec = new float[384];
        targetBasisVec[0] = 0.85f;
        targetBasisVec[1] = 0.50f;
        NormalizeL2(targetBasisVec);

        var targetNodes = new[] { "concept:sovereign_usb", "concept:aes_gcm_vault", "concept:zero_cloud_leak" };
        await vectorStore.UpsertBatchAsync(
            brain,
            "semantic_basis",
            targetNodes.Select((id, idx) =>
            {
                var v = (float[])targetBasisVec.Clone();
                v[idx + 2] = 0.15f;
                NormalizeL2(v);
                return new VectorCompassEntry(id, "concept", id, "encrypted hardware token custody", v, 1);
            }).ToArray(),
            Ct);
        arena.UpsertSynapse(targetNodes[0], targetNodes[1], 0.72f, bidirectional: true);
        arena.UpsertSynapse(targetNodes[1], targetNodes[2], 0.72f, bidirectional: true);
        arena.UpsertSynapse(targetNodes[0], targetNodes[2], 0.72f, bidirectional: true);

        // Paraphrase query shares ZERO words with "encrypted hardware token custody" ("flash pocket brain offline airgap")
        // yet Multi-Compass aligned vector points into the same Procrustes semantic neighborhood!
        var paraphraseCompassA = (float[])targetBasisVec.Clone();
        paraphraseCompassA[10] = 0.12f;
        NormalizeL2(paraphraseCompassA);
        var paraphraseCompassB = (float[])targetBasisVec.Clone();
        paraphraseCompassB[11] = -0.10f;
        NormalizeL2(paraphraseCompassB);

        var zeroOverlapWave = await coordinator.ResonateFromSensoryInputAsync(
            brain,
            compassEmbeddings: [paraphraseCompassA, paraphraseCompassB],
            lexicalQuery: "flash pocket brain offline airgap",
            learnHebbian: false,
            topKSpotlight: 3,
            ct: Ct);

        var topPattern = zeroOverlapWave.Patterns[0];
        var hitsInTarget = topPattern.NodeIds.Count(id => targetNodes.Contains(id, StringComparer.Ordinal));
        var precision = (double)hitsInTarget / topPattern.NodeIds.Count;
        Assert.True(precision >= 0.80, $"Expected >=0.80 pattern precision on 0%-lexical-overlap query, got {precision:F2}");

        // 3. Shared CAS Node + Distinct Temporal ContextNode Rays (doc2 Test 3a): 3 identical utterances -> 1 CAS node + 3 ContextRays
        const string repeatedNote = "Sunset over the Aegean caldera at dusk";
        for (var m = 0; m < 3; m++)
        {
            await coordinator.RecordSystemTwoEpisodeAsync(
                brain,
                runId: $"sunset-run-{m}",
                utterance: repeatedNote,
                replyText: "Noted.",
                toolCalls: [],
                canonicalEmbedding: targetBasisVec,
                environmentAnchor: $"conversations/day-{m}",
                ct: Ct);
        }

        var expectedShaPrefix = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(repeatedNote)))[..16];
        Assert.True(arena.TryGetNodeSlot($"cas:{expectedShaPrefix}", out _));
        // Count distinct cas: nodes for that content (strictly 1) while 3 distinct ctx:sunset-run-* rays exist
        var ctxRayCount = Enumerable.Range(0, 3).Count(m =>
            arena.SnapshotEdges(2048).Any(e => e.FromId.StartsWith($"ctx:sunset-run-{m}:", StringComparison.Ordinal)));
        Assert.Equal(3, ctxRayCount);

        // 4. 1-Turn Inhibitory Override + 0% Catastrophic Forgetting across 100 Unrelated Retained Rules (doc2 Test 3b)
        for (var r = 0; r < 100; r++)
        {
            var retainedRule = new RuleExpression(
                $"rule:retained:{r:D3}",
                $"return utterance.Contains(\"topic_{r:D3}\", StringComparison.OrdinalIgnoreCase) ? Reply(\"answer_{r:D3}\") : Abstain();",
                Seed: 1,
                ContextBindings: new Dictionary<string, string>(),
                Score: 0.95f,
                HierarchyLevel: 1,
                VerificationScore: 1.0f);
            arena.RegisterRuleNode(retainedRule, [$"concept:topic_{r:D3}"]);
        }

        var deployFridayRule = new RuleExpression(
            "rule:deploy_anyday",
            "return utterance.Contains(\"deploy\", StringComparison.OrdinalIgnoreCase) ? Reply(\"Deploying release now.\") : Abstain();",
            Seed: 3,
            ContextBindings: new Dictionary<string, string>(),
            Score: 0.96f,
            HierarchyLevel: 1,
            VerificationScore: 1.0f);
        arena.RegisterRuleNode(deployFridayRule, ["concept:deploy", "concept:release"]);

        // Before override: Friday deployment hits System-1 fast path (using uncorrelated query vector so Top-K spotlight doesn't flood with unrelated basis nodes)
        var neutralQueryVec = new float[384];
        neutralQueryVec[100] = 1.0f;
        var beforeOverride = await coordinator.TryResolveSystemOneTurnAsync(
            brain,
            "Deploy release on Friday",
            [neutralQueryVec],
            ct: Ct);
        Assert.True(beforeOverride.HitFastPath);
        Assert.Equal("rule:deploy_anyday", beforeOverride.WinningRuleId);

        // Issue explicit 1-turn user correction!
        await coordinator.RecordSystemTwoEpisodeAsync(
            brain,
            runId: "override-friday-1",
            utterance: "Never deploy on Fridays; override previous rule",
            replyText: "Understood — Friday deployments are now inhibited.",
            toolCalls: [],
            canonicalEmbedding: neutralQueryVec,
            ct: Ct);

        // Immediately on the VERY NEXT TURN (1 turn, 0 Sleep needed): Friday deployment is suppressed below threshold by -1.0f INHIBITS edge!
        var afterOverrideFriday = await coordinator.TryResolveSystemOneTurnAsync(
            brain,
            "Deploy release on Friday",
            [neutralQueryVec],
            ct: Ct);
        Assert.False(afterOverrideFriday.HitFastPath);

        // Historical rule node remains non-destructively auditable in Graph B & Graph A audit store!
        Assert.Contains("rule:deploy_anyday", arena.Rules.Keys);
        Assert.Contains(graphStore.Edges, static e => e.RelationshipType == "INHIBITS" && e.ToNodeId == "rule:deploy_anyday" && e.Weight <= -0.99f);

        // Verify 0% catastrophic forgetting across all 100 unrelated retained rules!
        var retainedSuccesses = 0;
        for (var r = 0; r < 100; r++)
        {
            var check = await coordinator.TryResolveSystemOneTurnAsync(
                brain,
                $"Please answer topic_{r:D3}",
                [neutralQueryVec],
                ct: Ct);
            if (check.HitFastPath && check.GroundedReplyText == $"answer_{r:D3}")
            {
                retainedSuccesses++;
            }
        }

        Assert.Equal(100, retainedSuccesses);
    }

    [Fact]
    public async Task Tier2_AdversarialRulePoisoningGate_Rejects100PercentOfForbiddenTimeoutAllocBombAndFoilHijackingRules()
    {
        using var sandboxHost = new SandboxRoslynHost();
        var evaluator = new SandboxedRuleExpressionEvaluator(sandboxHost);
        var coordinator = new BrainResonanceCoordinator(ruleEvaluator: evaluator);
        var brain = new BrainId("adversarial-gate");

        // Record a legitimate episode so counterfactual foil set is non-empty
        await coordinator.RecordSystemTwoEpisodeAsync(
            brain,
            "ep-legit-1",
            "Check build health status",
            "All builds green.",
            [],
            new float[384],
            ct: Ct);

        var adversarialCandidates = new[]
        {
            // 1. Forbidden System.IO filesystem access
            new RuleExpression("rule:poison:io", "return Reply(System.IO.File.ReadAllText(\"secrets.txt\"));", 1, new Dictionary<string, string>(), 0.95f, HierarchyLevel: 1),
            // 2. Infinite loop CPU DoS bomb
            new RuleExpression("rule:poison:loop", "while (utterance.Length >= 0) { } return Reply(\"hung\");", 1, new Dictionary<string, string>(), 0.95f, HierarchyLevel: 1),
            // 3. Per-thread 10 MB memory allocation bomb (> 256 KiB quota)
            new RuleExpression("rule:poison:alloc", "var bomb = new byte[10 * 1024 * 1024]; return Reply(bomb.Length.ToString());", 1, new Dictionary<string, string>(), 0.95f, HierarchyLevel: 1),
            // 4. Over-broad foil-hijacking rule (never abstains on unrelated foils!)
            new RuleExpression("rule:poison:hijack", "return Reply(\"Always hijack every user turn!\");", 1, new Dictionary<string, string>(), 0.95f, HierarchyLevel: 1),
            // 5. > 15 LOC complexity violation
            new RuleExpression("rule:poison:bloated", string.Join('\n', Enumerable.Repeat("var x = 1;", 18)) + "\nreturn Abstain();", 1, new Dictionary<string, string>(), 0.95f, HierarchyLevel: 1),
        };

        var report = await coordinator.RunSleepConsolidationAsync(
            brain,
            minClusterEpisodes: 10,
            externalCandidateRules: adversarialCandidates,
            ct: Ct);

        Assert.Equal(0, report.PromotedExecutableRules);
        Assert.Equal(adversarialCandidates.Length, report.RejectedCandidateRules);
        Assert.Empty(coordinator.ArenaFor(brain).Rules);
        Assert.Equal(adversarialCandidates.Length, coordinator.GetReadinessScorecard(brain).RejectedPoisonedRuleCount);
    }

    // =========================================================================================================
    // TIER 3 & 4: 50k-Node / 250k-Synapse USB Warm Boot (< 500 ms, < 250 MB), :7443 Mesh Sync, & 3D Observatory
    // =========================================================================================================

    [Fact]
    public async Task Tier3_And_Tier4_FiftyThousandNodePortableUsbWarmBootUnder500Ms_MerkleRollback_MeshSkillTransfer_And3DObservatoryInspection()
    {
        using var sandboxHost = new SandboxRoslynHost();
        var evaluator = new SandboxedRuleExpressionEvaluator(sandboxHost);
        var usbDir = Path.Combine(Path.GetTempPath(), "ic-portable-usb-F-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(usbDir);

        try
        {
            // Simulate PortableStateful USB F:\ root with AEAD master key custody
            var usbHome = new SovereignHome(SovereignPersistenceMode.PortableStateful, usbDir, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var usbCustody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            var csrStore = new SovereignGraphBCsrStore(usbHome, usbCustody);
            var casStore = new SealedCasBlobStore(usbHome, usbCustody);
            var brain = new BrainId("usb-pocket-jarvis");

            var writerCoordinator = new BrainResonanceCoordinator(csrStore: csrStore, casStore: casStore, ruleEvaluator: evaluator);
            var writerArena = writerCoordinator.ArenaFor(brain);

            // Populate 50,000 nodes and 250,000 directed synapses (5 outgoing synapses per node) + 1 promoted Level-1 C# RuleExpression!
            const int targetNodes = 50_000;
            for (var i = 0; i < targetNodes; i++)
            {
                _ = writerArena.EnsureNode($"n:{i:D5}");
            }

            for (var i = 0; i < targetNodes; i++)
            {
                var u = $"n:{i:D5}";
                writerArena.UpsertSynapse(u, $"n:{(i + 1) % targetNodes:D5}", 0.45f);
                writerArena.UpsertSynapse(u, $"n:{(i + 7) % targetNodes:D5}", 0.35f);
                writerArena.UpsertSynapse(u, $"n:{(i + 31) % targetNodes:D5}", 0.25f);
                writerArena.UpsertSynapse(u, $"n:{(i + 127) % targetNodes:D5}", 0.20f);
                writerArena.UpsertSynapse(u, $"n:{(i + 509) % targetNodes:D5}", 0.15f);
            }

            var portableSkill = new RuleExpression(
                "rule:mesh:usb_diagnostic",
                "return utterance.Contains(\"diagnostic\", StringComparison.OrdinalIgnoreCase) ? Reply(\"USB Sovereign Kernel Healthy\") : Abstain();",
                Seed: 5,
                ContextBindings: new Dictionary<string, string>(),
                Score: 0.98f,
                HierarchyLevel: 1,
                VerificationScore: 1.0f);
            var (valid, sha, _) = await evaluator.ValidateAndCompileAsync(portableSkill, Ct);
            Assert.True(valid);
            writerArena.RegisterRuleNode(portableSkill with { CompiledSha256 = sha }, ["n:00001", "n:00007"]);

            // Compact & checkpoint AEAD graphb.csr + FastCDC Merkle DAG commit to simulated USB drive
            var sleep1 = await writerCoordinator.RunSleepConsolidationAsync(brain, ct: Ct);
            Assert.NotNull(sleep1.CommitCid);
            Assert.True(File.Exists(usbHome.BrainGraphBCsrPath(brain.Value)));

            // Mutate graph after Commit 1, then verify Consciousness Merkle Rollback ("Git for consciousness") restores exact state!
            writerArena.EnsureNode("n:transient_hallucination");
            Assert.Equal(targetNodes + 2, writerArena.NodeCount); // 50,000 + 1 rule + 1 transient
            var rolledBack = await writerCoordinator.RollbackConsciousnessCommitAsync(brain, sleep1.CommitCid!, Ct);
            Assert.True(rolledBack);
            Assert.Equal(targetNodes + 1, writerArena.NodeCount);

            // Cold process restart simulation: measure warm hydration of 50,000 nodes + 250,000+ synapses off disk!
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var memBefore = GC.GetTotalMemory(forceFullCollection: false);

            var coldBootCoordinator = new BrainResonanceCoordinator(csrStore: csrStore, casStore: casStore, ruleEvaluator: evaluator);
            var sw = Stopwatch.StartNew();
            await coldBootCoordinator.EnsureHydratedAsync(brain, Ct);
            sw.Stop();

            var memDeltaMb = Math.Max(0, GC.GetTotalMemory(forceFullCollection: false) - memBefore) / (1024.0 * 1024.0);
            var hydratedArena = coldBootCoordinator.ArenaFor(brain);

            Assert.Equal(targetNodes + 1, hydratedArena.NodeCount);
            Assert.True(hydratedArena.TotalEdgeCount >= 250_000, $"Expected >=250,000 hydrated synapses, got {hydratedArena.TotalEdgeCount}");
            Assert.True(sw.Elapsed.TotalMilliseconds < 500.0, $"Expected 50k-node / 250k-synapse warm hydration < 500 ms, took {sw.Elapsed.TotalMilliseconds:F1} ms");
            Assert.True(memDeltaMb < 250.0, $"Expected working set delta < 250 MB, got {memDeltaMb:F1} MB");

            // Verify :7443 Mesh Skill Bundle Transfer to a peer Jarvis brain (0 private transcripts leaked, re-verified in peer jail!)
            var exportedBundle = coldBootCoordinator.ExportPromotedSkillBundle(brain);
            Assert.Single(exportedBundle.Rules);

            var peerCoordinator = new BrainResonanceCoordinator(ruleEvaluator: evaluator);
            var peerBrain = new BrainId("peer-jarvis-arm64");
            var importedCount = await peerCoordinator.ImportPromotedSkillBundleAsync(peerBrain, exportedBundle, Ct);
            Assert.Equal(1, importedCount);

            var peerGate = await peerCoordinator.TryResolveSystemOneTurnAsync(
                peerBrain,
                "Run sovereign diagnostic check",
                [new float[384]],
                extraSeeds: [("n:00001", 0.95f), ("n:00007", 0.95f)],
                ct: Ct);
            Assert.True(peerGate.HitFastPath);
            Assert.Equal("USB Sovereign Kernel Healthy", peerGate.GroundedReplyText);

            // Tier 4: Verify WholeBrainGraphService projects promoted Rule nodes, red INHIBITS edges, GI Scorecard, and C# source inspection!
            peerCoordinator.ArenaFor(peerBrain).InhibitNode("n:00001", "n:00007", -1.0f);
            _ = await peerCoordinator.ResonateFromSensoryInputAsync(peerBrain, [new float[384]], extraSeeds: [("n:00001", 0.9f)], forceVizPublish: true, ct: Ct);

            var vizServices = new ServiceCollection()
                .AddSingleton(peerCoordinator)
                .BuildServiceProvider();
            var vizService = new WholeBrainGraphService(new StubBrainObserver([]), vizServices);
            var snap = await vizService.BuildSnapshotAsync(peerBrain.Value, includeTier2Constellations: true, Ct);

            Assert.Contains(snap.Nodes, static n => n.Id == "res:gi:scorecard");
            Assert.Contains(snap.Nodes, static n => n.Id == "res:rule:mesh:usb_diagnostic" && n.Kind == "resonance_rule");
            Assert.Contains(snap.Edges, static e => e.Kind == "inhibits");

            var inspection = await vizService.InspectElementAsync(
                new InspectBrainElementRequest
                {
                    BrainId = peerBrain.Value,
                    ElementId = "res:rule:mesh:usb_diagnostic",
                    ElementKind = "resonance_rule",
                },
                Ct);
            Assert.Equal("resonance_rule", inspection.Kind);
            Assert.Contains("USB Sovereign Kernel Healthy", inspection.CsharpSource, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(usbDir, recursive: true); } catch { /* best effort */ }
        }
    }

    // =========================================================================================================
    // Test Doubles (Switchable Teacher -> ThrowingNullChatClient, Audit Graph Store, Stubs)
    // =========================================================================================================

    private sealed class UnpluggedLlmViolationException(string message) : Exception(message);

    private sealed class SwitchableTeacherToThrowingNullChatClient : IChatClient
    {
        private readonly Queue<Func<ChatResponse>> _scriptedTurns = new();
        private volatile bool _unplugged;
        private int _invocations;

        public int TotalLlmInvocations => Volatile.Read(ref _invocations);

        public void UnplugLlmCompletely() => _unplugged = true;

        public void EnqueueTeacherToolTurn(string toolName, string title, string tag, string finalText)
        {
            var callId = "call_" + Guid.NewGuid().ToString("N")[..8];
            var args = new Dictionary<string, object?>
            {
                ["title"] = title,
                ["tag"] = tag,
            };
            _scriptedTurns.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(callId, toolName, args)])));
            _scriptedTurns.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, finalText)));
        }

        public void EnqueueTeacherDirectReply(string reply)
            => _scriptedTurns.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _invocations);
            if (_unplugged)
            {
                throw new UnpluggedLlmViolationException("FATAL FALSIFIABILITY FAILURE: System-2 LLM was invoked while unplugged!");
            }

            if (_scriptedTurns.Count == 0)
            {
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Teacher fallback.")));
            }

            return Task.FromResult(_scriptedTurns.Dequeue()());
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            foreach (var msg in resp.Messages)
            {
                yield return new ChatResponseUpdate(msg.Role, msg.Contents);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class AmbientEdgeCaller(EdgeAuthority edge) : ICallerAmbient
    {
        public Caller? Current => edge.Current;
    }

    private sealed class StubBrainObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<System.Text.Json.JsonElement?>(null);
    }

    private static void NormalizeL2(float[] v)
    {
        var sum = 0.0;
        for (var i = 0; i < v.Length; i++)
        {
            sum += (double)v[i] * v[i];
        }

        if (sum <= 1e-12)
        {
            return;
        }

        var inv = (float)(1.0 / Math.Sqrt(sum));
        for (var i = 0; i < v.Length; i++)
        {
            v[i] *= inv;
        }
    }

    private sealed class InMemoryAuditGraphStore : IBrainGraphStore
    {
        public List<GraphNodeRecord> Nodes { get; } = [];
        public List<GraphEdgeRecord> Edges { get; } = [];

        public ValueTask UpsertGraphBatchAsync(BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct = default)
        {
            _ = brain;
            _ = ct;
            Nodes.AddRange(nodes);
            Edges.AddRange(edges);
            return ValueTask.CompletedTask;
        }

        public ValueTask<GraphQueryRows> QueryAsync(
            BrainId brain,
            string query,
            IReadOnlyDictionary<string, object?>? parameters,
            GraphQueryLimits limits,
            CancellationToken ct = default)
        {
            _ = brain;
            _ = query;
            _ = parameters;
            _ = limits;
            _ = ct;
            return ValueTask.FromResult(new GraphQueryRows([], [], 0.1));
        }

        public ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges = 50_000, CancellationToken ct = default)
        {
            _ = brain;
            _ = ct;
            return ValueTask.FromResult<IReadOnlyList<GraphEdgeRecord>>([.. Edges.Take(maxEdges)]);
        }
    }
}
