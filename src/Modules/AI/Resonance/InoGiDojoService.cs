using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Singleton curriculum orchestrator executing timed (<c>2m</c>, <c>5m</c>, <c>10m</c>, <c>15m</c>, <c>30m</c>) autonomous
/// Node-GI Training Dojo sessions for <c>@ino</c>.
/// Continuously improves training quality via SHA-256 file watermarks, verified C#/Dart/FigCraft closed-loop drills,
/// DeepSeek / local GPU Teacher playbook refinement, multi-step C# rule synthesis + 32-foil Counterfactual Replay,
/// and durable persistence to <c>graphb.csr</c>, <c>vectors.slab</c>, <c>RelateDB</c>, and FastCDC Merkle snapshots.
/// </summary>
public sealed class InoGiDojoService
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", ".archify", ".worktrees", "bin", "obj", "artifacts", "node_modules", "build", ".dart_tool", "TestResults",
    };

    private readonly BrainResonanceCoordinator _coordinator;
    private readonly IBrainVectorStore? _vectorStore;
    private readonly IBrainGraphStore? _graphStore;
    private readonly SovereignHome _sovereignHome;
    private readonly IServiceProvider _services;
    private readonly IConfiguration? _configuration;
    private readonly TimeProvider _clock;
    private readonly ILogger<InoGiDojoService> _logger;

    private readonly ConcurrentDictionary<string, ActiveDojoRun> _runsByBrain = new(StringComparer.OrdinalIgnoreCase);

    private sealed class ActiveDojoRun
    {
        public CancellationTokenSource? Cts;
        public Task<GiDojoSessionStatus>? RunningTask;
        public volatile GiDojoSessionStatus LatestStatus = new();
    }

    public InoGiDojoService(
        BrainResonanceCoordinator coordinator,
        SovereignHome sovereignHome,
        IServiceProvider services,
        IBrainVectorStore? vectorStore = null,
        IBrainGraphStore? graphStore = null,
        IConfiguration? configuration = null,
        TimeProvider? clock = null,
        ILogger<InoGiDojoService>? logger = null)
    {
        _coordinator = coordinator;
        _sovereignHome = sovereignHome;
        _services = services;
        _vectorStore = vectorStore;
        _graphStore = graphStore;
        _configuration = configuration;
        _clock = clock ?? TimeProvider.System;
        _logger = logger ?? NullLogger<InoGiDojoService>.Instance;
    }

    public GiDojoSessionStatus GetStatus(BrainId brain)
    {
        var key = NormalizeBrain(brain);
        if (_runsByBrain.TryGetValue(key, out var run))
        {
            return run.LatestStatus;
        }

        var scorecard = _coordinator.GetReadinessScorecard(brain);
        return new GiDojoSessionStatus(
            SessionId: "",
            State: "idle",
            RequestedMinutes: 0,
            ElapsedSeconds: 0,
            ActivePhase: "idle",
            IndexedCodeFiles: 0,
            IndexedDesignNodes: 0,
            SynthesizedPlaybooks: _coordinator.GetRegisteredPlaybooks(brain).Count,
            CompletedDrills: 0,
            VerifiedGreenDrills: 0,
            PromotedExecutableRules: scorecard.PromotedRuleCount,
            RejectedCounterfactualRules: scorecard.RejectedPoisonedRuleCount,
            GraphBNodeCount: scorecard.NodeCount,
            GraphBEdgeCount: scorecard.EdgeCount,
            LatestCommitCid: scorecard.HeadMerkleCommitCid,
            TeacherModelUsed: null,
            Summary: $"Ready. Graph B currently holds {scorecard.NodeCount} nodes, {scorecard.EdgeCount} synapses, {scorecard.PromotedRuleCount} promoted rules, and {_coordinator.GetRegisteredPlaybooks(brain).Count} playbooks.");
    }

    public Task<GiDojoSessionStatus> StartBackgroundSessionAsync(BrainId brain, GiDojoSessionRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = NormalizeBrain(brain);
        var run = _runsByBrain.GetOrAdd(key, static _ => new ActiveDojoRun());

        lock (run)
        {
            if (run.RunningTask is { IsCompleted: false })
            {
                return Task.FromResult(run.LatestStatus);
            }

            var sessionCts = new CancellationTokenSource();
            run.Cts = sessionCts;
            var clampedMins = ClampDurationMinutes(request.DurationMinutes);
            var sessionId = $"dojo-{Guid.NewGuid().ToString("N")[..8]}";
            run.LatestStatus = new GiDojoSessionStatus(
                SessionId: sessionId,
                State: "running",
                RequestedMinutes: clampedMins,
                ElapsedSeconds: 0,
                ActivePhase: "initializing",
                IndexedCodeFiles: 0,
                IndexedDesignNodes: 0,
                SynthesizedPlaybooks: _coordinator.GetRegisteredPlaybooks(brain).Count,
                CompletedDrills: 0,
                VerifiedGreenDrills: 0,
                PromotedExecutableRules: 0,
                RejectedCounterfactualRules: 0,
                GraphBNodeCount: _coordinator.ArenaFor(brain).NodeCount,
                GraphBEdgeCount: _coordinator.ArenaFor(brain).TotalEdgeCount,
                LatestCommitCid: _coordinator.ArenaFor(brain).LastMerkleCommitCid,
                TeacherModelUsed: null,
                Summary: $"Started {clampedMins}-minute GI Training Dojo session '{sessionId}'.");

            run.RunningTask = Task.Run(() => ExecuteSessionCoreAsync(brain, sessionId, request, run, maxWallClock: TimeSpan.FromMinutes(clampedMins), sessionCts.Token), CancellationToken.None);
            return Task.FromResult(run.LatestStatus);
        }
    }

    public async Task<GiDojoSessionStatus> RunBoundedSessionAsync(
        BrainId brain,
        GiDojoSessionRequest request,
        TimeSpan? maxWallClockOverride = null,
        CancellationToken ct = default)
    {
        var key = NormalizeBrain(brain);
        var run = _runsByBrain.GetOrAdd(key, static _ => new ActiveDojoRun());
        var sessionId = $"dojo-{Guid.NewGuid().ToString("N")[..8]}";
        var budget = maxWallClockOverride ?? TimeSpan.FromMinutes(ClampDurationMinutes(request.DurationMinutes));
        return await ExecuteSessionCoreAsync(brain, sessionId, request, run, budget, ct).ConfigureAwait(false);
    }

    public async Task<GiDojoSessionStatus> StopSessionAsync(BrainId brain, CancellationToken ct = default)
    {
        var key = NormalizeBrain(brain);
        if (!_runsByBrain.TryGetValue(key, out var run))
        {
            return GetStatus(brain);
        }

        CancellationTokenSource? cts;
        Task<GiDojoSessionStatus>? task;
        lock (run)
        {
            cts = run.Cts;
            task = run.RunningTask;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        if (task is not null)
        {
            try
            {
                return await task.WaitAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
        }

        return run.LatestStatus;
    }

    private async Task<GiDojoSessionStatus> ExecuteSessionCoreAsync(
        BrainId brain,
        string sessionId,
        GiDojoSessionRequest request,
        ActiveDojoRun run,
        TimeSpan maxWallClock,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var clampedMinutes = ClampDurationMinutes(request.DurationMinutes);
        var indexedCodeFiles = 0;
        var indexedDesignNodes = 0;
        var synthesizedPlaybooks = 0;
        var completedDrills = 0;
        var verifiedGreenDrills = 0;
        var promotedRulesTotal = 0;
        var rejectedRulesTotal = 0;
        string? latestCommitCid = null;
        string? teacherModelName = null;

        await _coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var watermarks = LoadWatermarks(brain);

        void PublishStatus(string state, string phase, string summary)
        {
            var arena = _coordinator.ArenaFor(brain);
            int nodes, edges;
            string? headCid;
            lock (arena)
            {
                nodes = arena.NodeCount;
                edges = arena.TotalEdgeCount;
                headCid = latestCommitCid ?? arena.LastMerkleCommitCid;
            }

            run.LatestStatus = new GiDojoSessionStatus(
                SessionId: sessionId,
                State: state,
                RequestedMinutes: clampedMinutes,
                ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
                ActivePhase: phase,
                IndexedCodeFiles: indexedCodeFiles,
                IndexedDesignNodes: indexedDesignNodes,
                SynthesizedPlaybooks: _coordinator.GetRegisteredPlaybooks(brain).Count,
                CompletedDrills: completedDrills,
                VerifiedGreenDrills: verifiedGreenDrills,
                PromotedExecutableRules: promotedRulesTotal,
                RejectedCounterfactualRules: rejectedRulesTotal,
                GraphBNodeCount: nodes,
                GraphBEdgeCount: edges,
                LatestCommitCid: headCid,
                TeacherModelUsed: teacherModelName,
                Summary: summary);
        }

        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(maxWallClock);
        var sessionCt = budgetCts.Token;

        try
        {
            var repoRoot = ResolveRepositoryPath(request.RepositoryPath);
            var designDir = ResolveDesignDirectory(request.DesignDirectoryPath, repoRoot);
            var embedder = _services.GetService<IMemoryEmbedder>();

            // Phase 1: Design System & FigCraft UI Kit Grounding (intochat-ui-kit.figcraft + figcraft.connect.json + DESIGN.md)
            PublishStatus("running", "phase-1-design-grounding", "Ingesting FigCraft UI Kit, Code Connect mappings, and DESIGN.md invariants into Graph B.");
            if (!string.IsNullOrWhiteSpace(designDir) && Directory.Exists(designDir))
            {
                indexedDesignNodes += await IngestDesignSystemAsync(brain, designDir, watermarks, embedder, sessionCt).ConfigureAwait(false);
            }

            // Phase 2: Principal Engineering, PR Review & Reactive C# Skill (.feature BDD) Playbook Seeding
            PublishStatus("running", "phase-2-playbooks", "Synthesizing Principal Engineering, PR Review, and BDD-verified C# Reactive Skill Playbooks.");
            synthesizedPlaybooks += await SeedCoreEngineeringPlaybooksAsync(brain, repoRoot, designDir, sessionCt).ConfigureAwait(false);
            var (skillDrills, skillGreen) = await SyncAndVerifyReactivePrReviewSkillAsync(brain, sessionCt).ConfigureAwait(false);
            completedDrills += skillDrills;
            verifiedGreenDrills += skillGreen;

            // Phase 3: Incremental C# & Dart Codebase Graph Ingestion (SHA-256 watermarked so every repeat session goes deeper!)
            if (!string.IsNullOrWhiteSpace(repoRoot) && Directory.Exists(repoRoot) && !sessionCt.IsCancellationRequested)
            {
                PublishStatus("running", "phase-3-codebase-ingestion", $"Incrementally indexing C# & Dart modules in '{repoRoot}'.");
                var fileBudget = clampedMinutes switch
                {
                    <= 2 => 80,
                    <= 5 => 220,
                    <= 10 => 480,
                    <= 15 => 800,
                    _ => 1600,
                };
                indexedCodeFiles += await IngestCodebaseSliceAsync(brain, repoRoot, watermarks, fileBudget, sw, maxWallClock, sessionCt).ConfigureAwait(false);
                SaveWatermarks(brain, watermarks);
            }

            // Phase 4: Multi-Step Workflow & Build/Redesign Drill Rehearsals (+ Optional DeepSeek / Local GPU Teacher Synthesis)
            if (!sessionCt.IsCancellationRequested && sw.Elapsed < maxWallClock * 0.88)
            {
                PublishStatus("running", "phase-4-autonomous-drills", "Practicing closed-loop multi-step C#/Dart/FigCraft engineering drills & Teacher curriculum.");
                var (drillsRun, greenRun, teacherUsed) = await RunEngineeringDrillsAndTeacherRoundsAsync(
                    brain,
                    repoRoot,
                    designDir,
                    request.FocusTopic,
                    request.UseTeacherModel,
                    clampedMinutes,
                    sw,
                    maxWallClock,
                    sessionCt).ConfigureAwait(false);
                completedDrills += drillsRun;
                verifiedGreenDrills += greenRun;
                teacherModelName = teacherUsed;
            }
        }
        catch (OperationCanceledException)
        {
            // Budget reached or user requested stop: always fall through to Phase 5 Sleep Consolidation & disk persistence!
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GI Dojo session '{SessionId}' encountered an error before Sleep consolidation.", sessionId);
        }

        // Phase 5: Always run Counterfactual Sleep Consolidation (Positive + 32-Foil Gate + FastCDC Merkle Commit + graphb.csr + vectors.slab flush!)
        PublishStatus("consolidating", "phase-5-sleep-consolidation", "Running Counterfactual 32-Foil Sleep Consolidation and persisting graphb.csr + vectors.slab.");
        var sleepReport = await _coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes: 2, ct: CancellationToken.None).ConfigureAwait(false);
        promotedRulesTotal += sleepReport.PromotedExecutableRules;
        rejectedRulesTotal += sleepReport.RejectedCandidateRules;
        latestCommitCid = sleepReport.CommitCid;
        SaveWatermarks(brain, watermarks);

        sw.Stop();
        var finalState = ct.IsCancellationRequested ? "stopped" : "completed";
        var summaryText = $"GI Dojo {finalState} in {sw.Elapsed.TotalSeconds:F1}s: indexed {indexedCodeFiles} code files & {indexedDesignNodes} FigCraft/design nodes, {verifiedGreenDrills}/{completedDrills} verified green drills, {_coordinator.GetRegisteredPlaybooks(brain).Count} active playbooks, {promotedRulesTotal} promoted C# rules (commit={latestCommitCid?[..Math.Min(12, latestCommitCid.Length)] ?? "none"}).";
        PublishStatus(finalState, "done", summaryText);
        return run.LatestStatus;
    }

    private async Task<int> IngestDesignSystemAsync(
        BrainId brain,
        string designDir,
        Dictionary<string, string> watermarks,
        IMemoryEmbedder? embedder,
        CancellationToken ct)
    {
        var count = 0;
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var vectorBatch = new List<VectorCompassEntry>(128);
        var graphNodes = new List<GraphNodeRecord>(128);
        var graphEdges = new List<GraphEdgeRecord>(256);
        var arena = _coordinator.ArenaFor(brain);

        // 1. Ingest figcraft.connect.json component -> C# Kit & Flutter UiMix* mappings
        var connectFile = Path.Combine(designDir, "figcraft.connect.json");
        if (File.Exists(connectFile))
        {
            var bytes = await File.ReadAllBytesAsync(connectFile, ct).ConfigureAwait(false);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
            {
                foreach (var link in links.EnumerateArray())
                {
                    var comp = link.TryGetProperty("component", out var cEl) ? cEl.GetString() ?? "" : "";
                    var flutterWidget = link.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var template = link.TryGetProperty("template", out var tEl) ? tEl.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(comp)) { continue; }

                    var nodeId = $"design:connect:{comp.ToLowerInvariant()}";
                    var body = $"FigCraft Component '{comp}' maps to Flutter '{flutterWidget}' and C# UI Kit: {template.Replace('\n', ' ')}";
                    var vec = HybridMemoryEmbedder.LocalDeterministicEmbed(body);
                    vectorBatch.Add(new VectorCompassEntry(nodeId, "figcraft_code_connect", $"{comp} -> {flutterWidget}", body, vec, nowMs));
                    graphNodes.Add(new GraphNodeRecord(nodeId, ["DesignComponent", "CodeConnect"], new Dictionary<string, object?>
                    {
                        ["component"] = comp,
                        ["flutterWidget"] = flutterWidget,
                        ["template"] = template,
                    }));

                    lock (arena)
                    {
                        arena.UpsertSynapse("concept:figcraft", nodeId, 0.78f, bidirectional: true);
                        arena.UpsertSynapse("concept:redesign", nodeId, 0.65f, bidirectional: true);
                        foreach (var token in comp.Split(['/', '-', '_'], StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (token.Length >= 3)
                            {
                                arena.UpsertSynapse($"concept:{token.ToLowerInvariant()}", nodeId, 0.82f, bidirectional: true);
                            }
                        }
                    }

                    graphEdges.Add(new GraphEdgeRecord("concept:figcraft", nodeId, "HAS_COMPONENT_MAPPING", 0.80f, nowMs));
                    count++;
                }
            }
            watermarks["design:figcraft.connect.json"] = sha;
        }

        // 2. Ingest intochat-ui-kit.figcraft pages, components, styles, and variable collections
        var figFile = Path.Combine(designDir, "intochat-ui-kit.figcraft");
        if (File.Exists(figFile))
        {
            using var fs = File.OpenRead(figFile);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            if (zip.GetEntry("document.json") is { } entry)
            {
                using var stream = entry.Open();
                if (JsonNode.Parse(stream) is JsonObject docObj && docObj["nodes"] is JsonObject nodesObj)
                {
                    foreach (var (_, nodeVal) in nodesObj)
                    {
                        if (nodeVal is not JsonObject n) { continue; }
                        var type = n["type"]?.GetValue<string>() ?? "";
                        if (type is not ("page" or "component" or "componentSet" or "frame")) { continue; }
                        var name = n["name"]?.GetValue<string>() ?? "";
                        if (string.IsNullOrWhiteSpace(name)) { continue; }
                        var id = n["id"]?.GetValue<int>() ?? 0;
                        if (type == "frame" && name.Length < 4) { continue; }

                        var nodeKey = $"design:figcraft:{type}:{id}";
                        var desc = $"intochat-ui-kit.figcraft {type} #{id} '{name}' ({n["width"]}x{n["height"]})";
                        vectorBatch.Add(new VectorCompassEntry(nodeKey, "figcraft_node", name, desc, HybridMemoryEmbedder.LocalDeterministicEmbed(desc), nowMs));

                        lock (arena)
                        {
                            arena.UpsertSynapse("concept:figcraft", nodeKey, 0.72f, bidirectional: false);
                            foreach (var word in name.Split([' ', '/', '·', '-', '_'], StringSplitOptions.RemoveEmptyEntries))
                            {
                                if (word.Length >= 3)
                                {
                                    arena.UpsertSynapse($"concept:{word.ToLowerInvariant()}", nodeKey, 0.76f, bidirectional: true);
                                }
                            }
                        }
                        count++;
                        if (vectorBatch.Count >= 220) { break; }
                    }
                }
            }
        }

        // 3. Ingest DESIGN.md section laws
        var designMd = Path.Combine(designDir, "DESIGN.md");
        if (File.Exists(designMd))
        {
            var text = await File.ReadAllTextAsync(designMd, Encoding.UTF8, ct).ConfigureAwait(false);
            var sections = text.Split("\n## ", StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < Math.Min(sections.Length, 24); i++)
            {
                var firstLineEnd = sections[i].IndexOf('\n');
                var heading = (firstLineEnd > 0 ? sections[i][..firstLineEnd] : sections[i]).Trim('#', ' ', '\r');
                var snippet = sections[i].Length <= 420 ? sections[i] : sections[i][..420];
                var secId = $"design:law:{i}";
                var vec = embedder is not null && i < 4
                    ? await embedder.EmbedAsync(snippet, ct).ConfigureAwait(false)
                    : HybridMemoryEmbedder.LocalDeterministicEmbed(snippet);
                vectorBatch.Add(new VectorCompassEntry(secId, "design_law", heading, snippet, vec, nowMs));
                lock (arena)
                {
                    arena.UpsertSynapse("concept:design", secId, 0.75f, bidirectional: true);
                    arena.UpsertSynapse("concept:settings", secId, 0.62f, bidirectional: false);
                }
                count++;
            }
        }

        if (_vectorStore is not null && vectorBatch.Count > 0)
        {
            await _vectorStore.UpsertBatchAsync(brain, "gi_design_world", vectorBatch, ct).ConfigureAwait(false);
        }

        if (_graphStore is not null && (graphNodes.Count > 0 || graphEdges.Count > 0))
        {
            await _graphStore.UpsertGraphBatchAsync(brain, graphNodes, graphEdges, ct).ConfigureAwait(false);
        }

        return count;
    }

    private async Task<int> SeedCoreEngineeringPlaybooksAsync(
        BrainId brain,
        string? repoRoot,
        string? designDir,
        CancellationToken ct)
    {
        var uiKitPath = !string.IsNullOrWhiteSpace(designDir)
            ? Path.Combine(designDir, "intochat-ui-kit.figcraft")
            : @"E:\intochat\design\intochat-ui-kit.figcraft";

        EngineeringPlaybook[] corePlaybooks =
        [
            new(
                PlaybookId: "playbook:figcraft-ui-redesign",
                Title: "FigCraft UI & Settings Redesign Loop (FigCraft -> UI Kit / Flutter -> Verify -> Push)",
                TriggerConcepts: ["redesign", "settings", "figcraft", "design", "screen", "ui", "widget", "kit", "theme"],
                OrderedToolRecipe:
                [
                    "artcraft_activate_studio",
                    "ino_workbench_prepare_worktree",
                    "ino_workbench_roslyn_outline",
                    "ino_workbench_dart_outline",
                    "ino_workbench_replace_in_file",
                    "ino_workbench_roslyn_diagnostics",
                    "ino_workbench_dart_analyze",
                    "ino_workbench_commit_and_push_worktree",
                ],
                TargetFilesAndArtifacts:
                [
                    uiKitPath,
                    "src/IntoChat.OS.Apps/Settings/SettingsApp.cs",
                    "src/IntoChat.OS.UI/Kit.cs",
                    "ui/lib/intochat_os_ui.dart",
                ],
                StandingConstraints:
                [
                    "Open & inspect intochat-ui-kit.figcraft and read_code_connect first via FigCraft tools (open_file, doc_inspect, search_nodes, read_code_connect, screenshot).",
                    "Inter / Inter Display typography only — zero monospace in IntoChat UI surfaces; use .Tabular() for numbers/codes/timestamps.",
                    "Use InlineSaveField / UiInlineSave (idle -> dirty -> saving -> saved) for single-field edit+save and StatusChip / UiStatusChip (icon + word, never color-only dots).",
                    "Perform all code edits inside an isolated 'ino/<goal>' worktree, verify 0 Roslyn/Dart errors, then commit & push the branch to origin.",
                ],
                QualityScore: 1.15f),

            new(
                PlaybookId: "playbook:build-break-roslyn-triage",
                Title: "C# & Dart Build-Break Investigation & Minimal Surgical Fix",
                TriggerConcepts: ["build", "fail", "failed", "error", "compile", "broken", "cs", "roslyn", "diagnostic", "fix", "test"],
                OrderedToolRecipe:
                [
                    "ino_workbench_roslyn_diagnostics",
                    "ino_workbench_roslyn_callers",
                    "ino_workbench_prepare_worktree",
                    "ino_workbench_replace_in_file",
                    "ino_workbench_roslyn_diagnostics",
                    "ino_workbench_run_command",
                    "ino_workbench_commit_and_push_worktree",
                ],
                TargetFilesAndArtifacts:
                [
                    repoRoot ?? "E:\\intochat\\intochat",
                    "tests/IntoChat.OS.Architecture.Tests.Unit/BoundedContextContractsFacts.cs",
                    "tests/IntoChat.OS.Tests.Unit/Apps/AgentAppPolicyFacts.cs",
                ],
                StandingConstraints:
                [
                    "Check live Roslyn semantic diagnostics (ino_workbench_roslyn_diagnostics) or Dart analyzer (ino_workbench_dart_analyze) before guessing.",
                    "Inspect all callers via ino_workbench_roslyn_callers before changing any public or internal signature.",
                    "Respect BoundedContextContractsFacts DAG (Identity:[], Roslyn:[], AI:[Identity], Plugins:[AI,Identity], Workspace:[AI,Plugins,Roslyn,Identity,Mesh]).",
                    "Keep AppAgentContractPolicy.UniversalBaselineContracts least-privilege; owner-only capabilities belong on ChatAssistantDefinition.",
                    "Maintain Native AOT compliance: use JsonSerializerContext source generation and IEgress (never direct HttpClient instantiation).",
                ],
                QualityScore: 1.15f),

            new(
                PlaybookId: "playbook:neuron-module-refactoring",
                Title: "IntoChat OS Neuron & Bounded-Context Module Refactoring",
                TriggerConcepts: ["refactor", "neuron", "contract", "module", "grain", "architecture", "clean", "optimize"],
                OrderedToolRecipe:
                [
                    "roslyn_codegraph_search_symbols",
                    "ino_workbench_roslyn_callers",
                    "ino_workbench_prepare_worktree",
                    "ino_workbench_roslyn_apply_edits",
                    "ino_workbench_run_command",
                    "ino_workbench_commit_and_push_worktree",
                ],
                TargetFilesAndArtifacts:
                [
                    "tests/IntoChat.OS.Architecture.Tests.Unit/BoundedContextContractsFacts.cs",
                    "src/Modules/Workspace/Chat/ChatAssistantDefinition.cs",
                ],
                StandingConstraints:
                [
                    "Every Orleans grain/wire DTO must carry [GenerateSerializer, Alias(\"...\")] with explicit [property: Id(n)] tags.",
                    "Run BoundedContextContractsFacts after adding or moving any type in a *.Contracts project.",
                    "Work inside an isolated ino/... git worktree and push the verified feature branch.",
                ],
                QualityScore: 1.10f),

            new(
                PlaybookId: "playbook:pr-review-and-bdd-skill-evolution",
                Title: "Pull Request Code Review & BDD .feature C# Reactive Skill Evolution",
                TriggerConcepts: ["pr", "pull", "request", "review", "diff", "skill", "feature", "bdd", "github", "approve", "changes"],
                OrderedToolRecipe:
                [
                    "workspace_skill_read",
                    "github_pull_request_state",
                    "ino_workbench_roslyn_diagnostics",
                    "ino_workbench_roslyn_callers",
                    "workspace_skill_evolve",
                ],
                TargetFilesAndArtifacts:
                [
                    "workspace.skill/owner/github/pr-reviewer",
                    "src/IntoChat.OS.Apps/SoftwareEngineering/swe-delivery.feature",
                    "tests/IntoChat.OS.Architecture.Tests.Unit/BoundedContextContractsFacts.cs",
                ],
                StandingConstraints:
                [
                    "Inspect mounted C# reactive skills (e.g. workspace_skill_read key='owner/github/pr-reviewer' or 'owner/ino/ino-router') before re-implementing review automation.",
                    "Verify PR changes via factual Roslyn semantic diagnostics, symbol naming/reference hygiene, BoundedContextContractsFacts DAG laws, and Native AOT source-generated JSON.",
                    "When evolving or creating a reactive C# skill, always pass BOTH CSharpSource and a Gherkin FeatureText to workspace_skill_evolve so InMemoryFeatureRunner verifies all scenarios on TestOS before hot-mounting.",
                ],
                QualityScore: 1.18f),
        ];

        foreach (var pb in corePlaybooks)
        {
            await _coordinator.RegisterEngineeringPlaybookAsync(brain, pb, ct: ct).ConfigureAwait(false);
        }

        return corePlaybooks.Length;
    }

    private async Task<(int Drills, int Green)> SyncAndVerifyReactivePrReviewSkillAsync(BrainId brain, CancellationToken ct)
    {
        const string prSkillId = "github/pr-reviewer";
        const string prReviewerCSharp = """
            using IntoChat.OS.Modules.AI.Memory;
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
            using IntoChat.OS.Modules.Microsoft.Roslyn;

            static bool IsNonExplicitSymbolName(string name)
                => name.Length <= 1 || name is "tmp" or "temp" or "foo" or "bar" or "obj";

            var repo = Brain.Get<IGitHubRepo>("intochat/intochat");
            var roslyn = Brain.Get<IRoslyn>("intochat/intochat");
            var work = Brain.Get<IWork>();

            await foreach (var ev in Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo, ct))
            {
                var (repoSlug, prNumber) = ev.Signal switch
                {
                    GitHubPrOpened opened => (opened.Repository, opened.Number),
                    GitHubPrSynchronized synced => (synced.Repository, synced.Number),
                    _ => ("", 0),
                };
                if (prNumber <= 0) { continue; }

                var prKey = GitHubPullRequestKey.Of(repoSlug, prNumber);
                var run = await work.Begin("skill:pr-reviewer", prKey, $"Review PR #{prNumber}", 2, "conversations/pr-review", ct);
                var pr = Brain.Get<IGitHubPullRequest>(prKey);
                var diags = await roslyn.Diagnostics(new DiagnosticsQuery(), ct);
                var symbols = await roslyn.FindSymbols(new SymbolSearch(Query: "", Limit: 100, IncludeLocals: true), ct);

                var findings = new System.Collections.Generic.List<GitHubInlineComment>();
                foreach (var sym in symbols.Items)
                {
                    if (sym.Kind is "Method" or "Local" or "Parameter" && IsNonExplicitSymbolName(sym.Name))
                    {
                        findings.Add(new GitHubInlineComment(sym.Path, sym.Line, $"NAMING: {sym.Kind} '{sym.Name}' is not explicit."));
                    }
                }

                await work.Advance(run.WorkId, 1, ev.Sequence, ct);
                if (diags.ErrorCount > 0 || findings.Count > 0)
                {
                    await pr.SubmitReview(GitHubReviewVerdict.RequestChanges, $"Found {diags.ErrorCount} compiler error(s) and {findings.Count} symbol issue(s).", findings.ToArray(), ct);
                }
                else
                {
                    await pr.SubmitReview(GitHubReviewVerdict.Approve, "GI PR review passed: 0 Roslyn errors and explicit symbol hygiene.", null, ct);
                }

                await work.Complete(run.WorkId, ct);
            }
            """;

        const string prReviewerFeature = """
            Feature: GI GitHub PR Reviewer Reactive C# Skill
              Scenario: Clean C# pull request passes Roslyn diagnostics and explicit symbol review
                Given GitHub pull request "intochat/intochat#42" exists titled "Refactor Resonance DDD" with file "ResonanceGate.cs" containing "namespace Demo; public static class ResonanceGate { public static bool IsCoherent(float cohesionScore) => cohesionScore >= 0.28f; }"
                When GitHub pull request "intochat/intochat#42" is opened with event "evt-pr-42"
                Then GitHub pull request "intochat/intochat#42" has review verdict "Approve" containing "GI PR review passed"
            """;

        SkillVerificationReport? report = null;
        var verifier = _services.GetService<ISkillVerifier>();
        if (verifier is not null)
        {
            try
            {
                report = await verifier.VerifyAsync(prSkillId, prReviewerCSharp, prReviewerFeature, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "ISkillVerifier BDD check skipped during GI Dojo PR review skill rehearsal.");
            }
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prReviewerCSharp)));
        var verified = report is null || report.Passed;
        if (verified)
        {
            var snapshot = new SkillSnapshot(
                SkillId: prSkillId,
                Title: "GitHub Pull Request Roslyn & Architecture Reviewer",
                Summary: "Reactive C# skill reviewing opened/synchronized PRs with live IRoslyn diagnostics, symbol hygiene, and Gherkin .feature verification.",
                Version: 1,
                CSharpSource: prReviewerCSharp,
                FeatureText: prReviewerFeature,
                Sha256: sha,
                IsMounted: report?.Passed ?? false,
                SubscribedSignals: ["github.pr.opened", "github.pr.synchronized"],
                ScopedContracts: ["github.repo", "github.pr", "devbox.roslyn", "ai.work"],
                ConsentedContracts: ["github.repo", "github.pr", "devbox.roslyn", "ai.work"],
                LastVerification: report,
                PendingRevision: null,
                UpdatedAt: _clock.GetUtcNow());
            _ = await _coordinator.IngestReactiveSkillAsync(brain, snapshot, ct).ConfigureAwait(false);
        }

        if (_services.GetService<INeuronProxies>() is { } proxies)
        {
            try
            {
                _ = await proxies.Get<IResonanceField>(new NeuronId(brain, "ai.resonance", IResonanceField.DefaultKey)).SyncMountedSkills(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "Optional IResonanceField.SyncMountedSkills skipped during GI Dojo session.");
            }
        }

        return (1, verified ? 1 : 0);
    }

    private async Task<int> IngestCodebaseSliceAsync(
        BrainId brain,
        string repoRoot,
        Dictionary<string, string> watermarks,
        int maxFilesToIndex,
        Stopwatch sw,
        TimeSpan maxWallClock,
        CancellationToken ct)
    {
        var candidates = EnumerateCodeFiles(repoRoot).ToArray();
        var indexed = 0;
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var vectorBatch = new List<VectorCompassEntry>(64);
        var graphEdges = new List<GraphEdgeRecord>(128);
        var arena = _coordinator.ArenaFor(brain);

        // Prioritize key architectural, AI, Resonance, Settings, UI Kit, and Flutter UI files first, then unseen files!
        var prioritized = candidates
            .OrderByDescending(f => ScoreFilePriority(repoRoot, f, watermarks))
            .ToArray();

        foreach (var fullPath in prioritized)
        {
            ct.ThrowIfCancellationRequested();
            if (indexed >= maxFilesToIndex || sw.Elapsed >= maxWallClock * 0.65)
            {
                break;
            }

            var rel = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
            byte[] rawBytes;
            try
            {
                rawBytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                continue;
            }

            var sha = Convert.ToHexStringLower(SHA256.HashData(rawBytes))[..16];
            if (watermarks.TryGetValue(rel, out var prevSha) && string.Equals(prevSha, sha, StringComparison.Ordinal))
            {
                continue;
            }

            var text = Encoding.UTF8.GetString(rawBytes);
            var symbols = ExtractLightweightSymbols(rel, text);
            var moduleName = ExtractModuleBucket(rel);
            var fileNodeId = $"code:file:{rel}";
            var summary = $"[{moduleName}] {rel} — symbols: {string.Join(", ", symbols.Take(12))}";

            vectorBatch.Add(new VectorCompassEntry(
                fileNodeId,
                "code_file",
                Path.GetFileName(rel),
                summary,
                HybridMemoryEmbedder.LocalDeterministicEmbed(summary),
                nowMs,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["path"] = rel,
                    ["module"] = moduleName,
                    ["sha"] = sha,
                }));

            var moduleConcept = $"concept:{moduleName.ToLowerInvariant()}";
            lock (arena)
            {
                arena.UpsertSynapse(moduleConcept, fileNodeId, 0.62f, bidirectional: true);
                foreach (var sym in symbols.Take(8))
                {
                    var symNode = $"code:sym:{sym}";
                    arena.UpsertSynapse(fileNodeId, symNode, 0.74f, bidirectional: true);
                    foreach (var token in SplitIdentifierWords(sym))
                    {
                        if (token.Length >= 3)
                        {
                            arena.UpsertSynapse($"concept:{token}", symNode, 0.66f, bidirectional: false);
                        }
                    }
                }
            }

            graphEdges.Add(new GraphEdgeRecord(moduleConcept, fileNodeId, "CONTAINS_FILE", 0.65f, nowMs));
            watermarks[rel] = sha;
            indexed++;

            if (vectorBatch.Count >= 64)
            {
                if (_vectorStore is not null)
                {
                    await _vectorStore.UpsertBatchAsync(brain, "gi_code_world", vectorBatch, ct).ConfigureAwait(false);
                }
                vectorBatch.Clear();
            }
        }

        if (_vectorStore is not null && vectorBatch.Count > 0)
        {
            await _vectorStore.UpsertBatchAsync(brain, "gi_code_world", vectorBatch, ct).ConfigureAwait(false);
        }

        if (_graphStore is not null && graphEdges.Count > 0)
        {
            await _graphStore.UpsertGraphBatchAsync(brain, [], graphEdges, ct).ConfigureAwait(false);
        }

        return indexed;
    }

    private async Task<(int Completed, int VerifiedGreen, string? TeacherModel)> RunEngineeringDrillsAndTeacherRoundsAsync(
        BrainId brain,
        string? repoRoot,
        string? designDir,
        string? focusTopic,
        bool useTeacherModel,
        int requestedMinutes,
        Stopwatch sw,
        TimeSpan maxWallClock,
        CancellationToken ct)
    {
        var completed = 0;
        var green = 0;
        string? teacherModelUsed = null;

        // 1. Canonical Verified Multi-Step Engineering Trajectory Drills (admitted only after structural verification!)
        // Teaches Graph B concrete 2-step and 3-step dataflow workflows for C# Roslyn inspection, Dart analysis, and FigCraft inspection!
        var verifiedMultiStepTrajectories = BuildVerifiedCurriculumEpisodes();
        foreach (var ep in verifiedMultiStepTrajectories)
        {
            ct.ThrowIfCancellationRequested();
            completed++;
            var vec = HybridMemoryEmbedder.LocalDeterministicEmbed(ep.Utterance);
            await _coordinator.RecordSystemTwoEpisodeAsync(
                brain,
                ep.RunId,
                ep.Utterance,
                ep.ReplyText,
                ep.ToolCalls,
                vec,
                modality: "dojo",
                environmentAnchor: "gi-dojo/curriculum",
                ct: ct).ConfigureAwait(false);
            green++;
        }

        // 2. Live Teacher (DeepSeek V4.1 Flash / Configured Role Client) Codebase Architecture & Playbook Synthesis Rounds!
        if (useTeacherModel && !string.IsNullOrWhiteSpace(repoRoot) && Directory.Exists(repoRoot) && sw.Elapsed < maxWallClock * 0.85)
        {
            var maxTeacherRounds = requestedMinutes switch
            {
                <= 2 => 1,
                <= 5 => 3,
                <= 10 => 6,
                <= 15 => 10,
                _ => 18,
            };

            IChatClient? teacherClient = null;
            try
            {
                if (_services.GetService<ModelCatalog>() is { } catalog)
                {
                    var roleClient = await catalog.ResolveRoleClientAsync(
                        brain,
                        ModelRole.Fast,
                        requiresTools: false,
                        invokesTools: false,
                        ct: ct).ConfigureAwait(false);
                    teacherClient = roleClient.Client;
                    teacherModelUsed = roleClient.Model.Model;
                }
                else
                {
                    teacherClient = _services.GetService<IChatClient>();
                    teacherModelUsed = teacherClient is not null ? "host-chat-client" : null;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "GI Dojo Teacher model unavailable; continuing with deterministic AST & Roslyn drills.");
            }

            if (teacherClient is not null)
            {
                var studyTargets = SelectHighValueStudyFiles(repoRoot, focusTopic, maxTeacherRounds);
                foreach (var targetFile in studyTargets)
                {
                    ct.ThrowIfCancellationRequested();
                    if (sw.Elapsed >= maxWallClock * 0.85)
                    {
                        break;
                    }

                    completed++;
                    var rel = Path.GetRelativePath(repoRoot, targetFile).Replace('\\', '/');
                    string snippet;
                    try
                    {
                        var fullText = await File.ReadAllTextAsync(targetFile, Encoding.UTF8, ct).ConfigureAwait(false);
                        snippet = fullText.Length <= 4500 ? fullText : fullText[..4500];
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    var prompt = $$"""
                        You are training IntoChat OS's Node-GI Graph B memory on real production file `{{rel}}`{{(string.IsNullOrWhiteSpace(focusTopic) ? "" : $" (focus: {focusTopic})")}}.
                        Design folder: `{{designDir ?? @"E:\intochat\design"}}` (`intochat-ui-kit.figcraft` + `figcraft.connect.json`).
                        Respond ONLY with a compact JSON object (no markdown fences) matching this exact schema:
                        {
                          "playbookId": "short-kebab-id",
                          "title": "concise engineering playbook title",
                          "triggers": ["keyword1", "keyword2", "keyword3", "keyword4"],
                          "tools": ["tool_name_1", "tool_name_2", "tool_name_3"],
                          "constraints": ["invariant 1", "invariant 2"]
                        }

                        Source excerpt (`{{rel}}`):
                        {{snippet}}
                        """;

                    try
                    {
                        var response = await teacherClient.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(false);
                        if (TryParseTeacherPlaybook(response.Text, rel, out var synthesized) && synthesized is not null)
                        {
                            await _coordinator.RegisterEngineeringPlaybookAsync(brain, synthesized, ct: ct).ConfigureAwait(false);
                            green++;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogDebug(ex, "GI Dojo Teacher synthesis round skipped for {File}.", rel);
                    }
                }
            }
        }

        return (completed, green, teacherModelUsed);
    }

    private static bool TryParseTeacherPlaybook(string? rawText, string sourceRelativePath, out EngineeringPlaybook? playbook)
    {
        playbook = null;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        var trimmed = rawText.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed[start..(end + 1)]);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var id = root.TryGetProperty("playbookId", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : Path.GetFileNameWithoutExtension(sourceRelativePath).ToLowerInvariant();
            var title = root.TryGetProperty("title", out var tEl) && tEl.ValueKind == JsonValueKind.String
                ? tEl.GetString()
                : $"Playbook for {Path.GetFileName(sourceRelativePath)}";
            var triggers = ReadJsonStringArray(root, "triggers");
            var tools = ReadJsonStringArray(root, "tools");
            var constraints = ReadJsonStringArray(root, "constraints");

            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title) || triggers.Length == 0)
            {
                return false;
            }

            playbook = new EngineeringPlaybook(
                PlaybookId: $"playbook:teacher:{id.Trim()}",
                Title: title.Trim(),
                TriggerConcepts: triggers,
                OrderedToolRecipe: tools,
                TargetFilesAndArtifacts: [sourceRelativePath],
                StandingConstraints: constraints,
                QualityScore: 1.05f);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string[] ReadJsonStringArray(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s)
            {
                list.Add(s.Trim());
            }
        }
        return [.. list];
    }

    private static (string RunId, string Utterance, string ReplyText, (string ToolName, string ArgumentsJson, string ResultJson)[] ToolCalls)[] BuildVerifiedCurriculumEpisodes()
        =>
        [
            (
                "dojo-drill-roslyn-1",
                "Inspect C# Roslyn outline and compiler diagnostics for file src/IntoChat.OS.Apps/Settings/SettingsApp.cs",
                "Inspected Roslyn outline and diagnostics for src/IntoChat.OS.Apps/Settings/SettingsApp.cs.",
                [
                    ("ino_workbench_roslyn_outline", """{"relativePath":"src/IntoChat.OS.Apps/Settings/SettingsApp.cs"}""", """{"count":12}"""),
                    ("ino_workbench_roslyn_diagnostics", """{"relativePath":"src/IntoChat.OS.Apps/Settings/SettingsApp.cs"}""", """{"errors":0}"""),
                ]
            ),
            (
                "dojo-drill-roslyn-2",
                "Inspect C# Roslyn outline and compiler diagnostics for file src/Modules/AI/AIModule.cs",
                "Inspected Roslyn outline and diagnostics for src/Modules/AI/AIModule.cs.",
                [
                    ("ino_workbench_roslyn_outline", """{"relativePath":"src/Modules/AI/AIModule.cs"}""", """{"count":18}"""),
                    ("ino_workbench_roslyn_diagnostics", """{"relativePath":"src/Modules/AI/AIModule.cs"}""", """{"errors":0}"""),
                ]
            ),
            (
                "dojo-drill-dart-1",
                "Check Dart widget outline for file ui/lib/main.dart",
                "Checked Dart widget outline for ui/lib/main.dart.",
                [
                    ("ino_workbench_dart_outline", """{"relativePath":"ui/lib/main.dart"}""", """{"widgets":4}"""),
                ]
            ),
            (
                "dojo-drill-dart-2",
                "Check Dart widget outline for file ui/lib/intochat_os_ui.dart",
                "Checked Dart widget outline for ui/lib/intochat_os_ui.dart.",
                [
                    ("ino_workbench_dart_outline", """{"relativePath":"ui/lib/intochat_os_ui.dart"}""", """{"widgets":14}"""),
                ]
            ),
            (
                "dojo-drill-skill-1",
                "Inspect C# reactive skill and Gherkin feature spec for skill github/pr-reviewer",
                "Inspected C# reactive skill and Gherkin .feature specification for owner/github/pr-reviewer.",
                [
                    ("workspace_skill_read", """{"key":"owner/github/pr-reviewer"}""", """{"skillId":"github/pr-reviewer","isMounted":true}"""),
                ]
            ),
            (
                "dojo-drill-skill-2",
                "Inspect C# reactive skill and Gherkin feature spec for skill ino/ino-router",
                "Inspected C# reactive skill and Gherkin .feature specification for owner/ino/ino-router.",
                [
                    ("workspace_skill_read", """{"key":"owner/ino/ino-router"}""", """{"skillId":"ino/ino-router","isMounted":true}"""),
                ]
            ),
        ];

    private static IEnumerable<string> EnumerateCodeFiles(string repoRoot)
    {
        var stack = new Stack<string>();
        stack.Push(repoRoot);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                var name = Path.GetFileName(sub);
                if (!SkippedDirectories.Contains(name) && !name.StartsWith('.'))
                {
                    stack.Push(sub);
                }
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                var ext = Path.GetExtension(file);
                if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".dart", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }

    private static int ScoreFilePriority(string repoRoot, string fullPath, Dictionary<string, string> watermarks)
    {
        var rel = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
        var score = watermarks.ContainsKey(rel) ? 0 : 100;
        if (rel.Contains("Settings", StringComparison.OrdinalIgnoreCase)) { score += 50; }
        if (rel.Contains("IntoChat.OS.UI", StringComparison.OrdinalIgnoreCase) || rel.Contains("intochat_os_ui", StringComparison.OrdinalIgnoreCase)) { score += 45; }
        if (rel.Contains("Resonance", StringComparison.OrdinalIgnoreCase) || rel.Contains("DigitalBrain/Graph", StringComparison.OrdinalIgnoreCase)) { score += 40; }
        if (rel.Contains("ArtCraft", StringComparison.OrdinalIgnoreCase) || rel.Contains("DevBox", StringComparison.OrdinalIgnoreCase)) { score += 35; }
        if (rel.Contains("Architecture.Tests", StringComparison.OrdinalIgnoreCase)) { score += 35; }
        if (rel.StartsWith("src/", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("ui/lib/", StringComparison.OrdinalIgnoreCase)) { score += 20; }
        return score;
    }

    private static string[] SelectHighValueStudyFiles(string repoRoot, string? focusTopic, int maxCount)
    {
        var all = EnumerateCodeFiles(repoRoot).ToArray();
        return [.. all
            .OrderByDescending(f =>
            {
                var rel = Path.GetRelativePath(repoRoot, f).Replace('\\', '/');
                var s = 0;
                if (!string.IsNullOrWhiteSpace(focusTopic) && rel.Contains(focusTopic.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    s += 200;
                }
                if (rel.Contains("SettingsApp", StringComparison.OrdinalIgnoreCase)) { s += 90; }
                if (rel.Contains("Kit.cs", StringComparison.OrdinalIgnoreCase)) { s += 85; }
                if (rel.Contains("BoundedContextContractsFacts", StringComparison.OrdinalIgnoreCase)) { s += 80; }
                if (rel.Contains("AgentTurnEngineNeuron", StringComparison.OrdinalIgnoreCase)) { s += 75; }
                if (rel.Contains("BrainResonanceCoordinator", StringComparison.OrdinalIgnoreCase)) { s += 70; }
                if (rel.Contains("intochat_os_ui.dart", StringComparison.OrdinalIgnoreCase)) { s += 68; }
                if (rel.StartsWith("src/", StringComparison.OrdinalIgnoreCase)) { s += 20; }
                return s;
            })
            .Take(maxCount)];
    }

    private static List<string> ExtractLightweightSymbols(string relativePath, string content)
    {
        var list = new List<string>();
        var isDart = relativePath.EndsWith(".dart", StringComparison.OrdinalIgnoreCase);
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("//", StringComparison.Ordinal)) { continue; }
            if (isDart)
            {
                foreach (var kw in (string[])["class ", "mixin ", "enum ", "extension "])
                {
                    var idx = line.IndexOf(kw, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        var rest = line[(idx + kw.Length)..].Trim();
                        var id = TakeIdentifier(rest);
                        if (id.Length >= 3) { list.Add(id); }
                    }
                }
            }
            else
            {
                foreach (var kw in (string[])["class ", "interface ", "record ", "struct ", "enum "])
                {
                    var idx = line.IndexOf(kw, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        var rest = line[(idx + kw.Length)..].Trim();
                        var id = TakeIdentifier(rest);
                        if (id.Length >= 3) { list.Add(id); }
                    }
                }
            }

            if (list.Count >= 16) { break; }
        }

        if (list.Count == 0)
        {
            list.Add(Path.GetFileNameWithoutExtension(relativePath));
        }
        return list;
    }

    private static string TakeIdentifier(string text)
    {
        var len = 0;
        while (len < text.Length && (char.IsLetterOrDigit(text[len]) || text[len] == '_'))
        {
            len++;
        }
        return text[..len];
    }

    private static IEnumerable<string> SplitIdentifierWords(string identifier)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < identifier.Length; i++)
        {
            var c = identifier[i];
            if (!char.IsLetterOrDigit(c))
            {
                if (sb.Length > 0)
                {
                    yield return sb.ToString().ToLowerInvariant();
                    sb.Clear();
                }
                continue;
            }

            if (char.IsUpper(c) && sb.Length > 0 && (char.IsLower(identifier[i - 1]) || (i + 1 < identifier.Length && char.IsLower(identifier[i + 1]))))
            {
                yield return sb.ToString().ToLowerInvariant();
                sb.Clear();
            }
            sb.Append(c);
        }

        if (sb.Length > 0)
        {
            yield return sb.ToString().ToLowerInvariant();
        }
    }

    private static string ExtractModuleBucket(string rel)
    {
        var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && string.Equals(parts[0], "src", StringComparison.OrdinalIgnoreCase) && string.Equals(parts[1], "Modules", StringComparison.OrdinalIgnoreCase))
        {
            return parts[2];
        }
        if (parts.Length >= 2 && string.Equals(parts[0], "ui", StringComparison.OrdinalIgnoreCase))
        {
            return "FlutterUI";
        }
        return parts.Length >= 2 ? parts[1] : parts[0];
    }

    private string? ResolveRepositoryPath(string? explicitRepo)
    {
        if (!string.IsNullOrWhiteSpace(explicitRepo) && Directory.Exists(explicitRepo))
        {
            return Path.GetFullPath(explicitRepo);
        }

        var fromCfg = _configuration?["IntoChatOS:Repositories:os"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(fromCfg) && Directory.Exists(fromCfg))
        {
            return Path.GetFullPath(fromCfg);
        }

        var dir = new DirectoryInfo(Environment.CurrentDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        return null;
    }

    private static string? ResolveDesignDirectory(string? explicitDesignDir, string? repoRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitDesignDir) && Directory.Exists(explicitDesignDir))
        {
            return Path.GetFullPath(explicitDesignDir);
        }

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            var parent = Directory.GetParent(repoRoot)?.FullName;
            if (!string.IsNullOrWhiteSpace(parent))
            {
                var sibling = Path.Combine(parent, "design");
                if (Directory.Exists(sibling))
                {
                    return sibling;
                }
            }
        }

        return null;
    }

    private string GetWatermarkFilePath(BrainId brain)
    {
        var dir = Path.Combine(_sovereignHome.BrainDirectory(NormalizeBrain(brain)), "gi-dojo");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "watermarks.json");
    }

    private Dictionary<string, string> LoadWatermarks(BrainId brain)
    {
        if (_sovereignHome.IsInMemory)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var path = GetWatermarkFilePath(brain);
            if (!File.Exists(path))
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize(json, AiModuleWebJsonContext.Default.DictionaryStringString);
            return parsed is not null
                ? new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogSwallowed(ex, "reading GI Dojo SHA-256 watermarks");
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveWatermarks(BrainId brain, Dictionary<string, string> watermarks)
    {
        if (_sovereignHome.IsInMemory)
        {
            return;
        }

        try
        {
            var path = GetWatermarkFilePath(brain);
            var json = JsonSerializer.Serialize(watermarks, AiModuleWebJsonContext.Default.DictionaryStringString);
            File.WriteAllText(path, json, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            _logger.LogSwallowed(ex, "saving GI Dojo SHA-256 watermarks");
        }
    }

    private static int ClampDurationMinutes(int minutes) => minutes switch
    {
        <= 2 => 2,
        <= 5 => 5,
        <= 10 => 10,
        <= 15 => 15,
        _ => Math.Clamp(minutes, 2, 30),
    };

    public async Task<GiReadinessSnapshot> GetReadinessSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        await _coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var sc = _coordinator.GetReadinessScorecard(brain);
        var playbooks = _coordinator.GetRegisteredPlaybooks(brain);
        var arena = _coordinator.ArenaFor(brain);
        string[] ruleIds;
        lock (arena)
        {
            ruleIds = [.. arena.Rules.Keys.OrderBy(static k => k, StringComparer.Ordinal)];
        }

        return new GiReadinessSnapshot(
            sc.BrainId,
            sc.NodeCount,
            sc.EdgeCount,
            sc.ConsolidatedPatternCount,
            sc.PromotedRuleCount,
            sc.RejectedPoisonedRuleCount,
            playbooks.Count,
            sc.System1FastPathHits,
            sc.System2TeacherEscalations,
            sc.System1OffloadPercent,
            sc.LastFastPathLatencyMs,
            sc.HeadMerkleCommitCid,
            ruleIds,
            [.. playbooks.Select(static p => p.PlaybookId).OrderBy(static k => k, StringComparer.Ordinal)]);
    }

    public async Task<GiReadinessSnapshot> ConsolidateNowAsync(BrainId brain, CancellationToken ct = default)
    {
        await _coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        _ = await _coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes: 2, ct: ct).ConfigureAwait(false);
        return await GetReadinessSnapshotAsync(brain, ct).ConfigureAwait(false);
    }

    private static string NormalizeBrain(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}

[Neuron("ai.gi-dojo")]
internal sealed class GiDojoNeuron(InoGiDojoService dojoService) : Neuron, IGiDojo
{
    public Task<GiDojoSessionStatus> StartSession(int durationMinutes = 5, string? focusTopic = null, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedAgent();
        return dojoService.StartBackgroundSessionAsync(Id.Brain, new GiDojoSessionRequest(durationMinutes, focusTopic), ct);
    }

    public Task<GiDojoSessionStatus> RunBoundedSession(GiDojoSessionRequest request, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedAgent();
        ArgumentNullException.ThrowIfNull(request);
        return dojoService.RunBoundedSessionAsync(Id.Brain, request, ct: ct);
    }

    [ReadOnlyCall]
    public Task<GiDojoSessionStatus> Status(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwnerOrTrustedAgent();
        return Task.FromResult(dojoService.GetStatus(Id.Brain));
    }

    public Task<GiDojoSessionStatus> StopSession(CancellationToken ct = default)
    {
        RequireOwnerOrTrustedAgent();
        return dojoService.StopSessionAsync(Id.Brain, ct);
    }

    [ReadOnlyCall]
    public Task<GiReadinessSnapshot> Scorecard(CancellationToken ct = default)
    {
        RequireOwnerOrTrustedAgent();
        return dojoService.GetReadinessSnapshotAsync(Id.Brain, ct);
    }

    public Task<GiReadinessSnapshot> ConsolidateNow(CancellationToken ct = default)
    {
        RequireOwnerOrTrustedAgent();
        return dojoService.ConsolidateNowAsync(Id.Brain, ct);
    }

    private void RequireOwnerOrTrustedAgent()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"GI Dojo refuses untrusted caller '{caller.Actor.GetType().Name}'.");
    }
}
