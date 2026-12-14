using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Universal, domain-agnostic 2-stage Knot-GI Training Dojo (<c>2m–30m</c> bounded sessions):
/// <list type="number">
///   <item><b>Stage A (0-Token Ingestion):</b> Walks any target directory, computes SHA-256 CAS Knots, extracts language-agnostic structural Knots, embeds via local compass, and inhibits deleted files with <c>-1.0f</c>.</item>
///   <item><b>Stage B (System-2 Teacher Exploration):</b> Uses any configured Teacher <see cref="IChatClient"/> to distill atomic Zettel-Knots in STE-100 phrasing and run 32-foil real-arena Sleep Consolidation.</item>
/// </list>
/// Zero hardcoded C#, Dart, FigCraft, or domain-specific drills.
/// </summary>
public sealed class InoGiDojoService
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", ".archify", ".worktrees", "bin", "obj", "artifacts", "node_modules", "build", ".dart_tool", "TestResults", "__pycache__", "target", "dist",
    };

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp", ".mp3", ".wav", ".ogg", ".mp4", ".webm",
        ".zip", ".tar", ".gz", ".7z", ".exe", ".dll", ".so", ".dylib", ".pdb", ".woff", ".woff2", ".ttf", ".pdf",
    };

    private readonly BrainResonanceCoordinator _coordinator;
    private readonly IBrainVectorStore? _vectorStore;
    private readonly IBrainGraphStore? _graphStore;
    private readonly SovereignHome _sovereignHome;
    private readonly IServiceProvider _services;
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
        TimeProvider? clock = null,
        ILogger<InoGiDojoService>? logger = null)
    {
        _coordinator = coordinator;
        _sovereignHome = sovereignHome;
        _services = services;
        _vectorStore = vectorStore;
        _graphStore = graphStore;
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
        var zettels = _coordinator.GetRegisteredZettels(brain).Count;
        return new GiDojoSessionStatus(
            SessionId: "",
            State: "idle",
            RequestedMinutes: 0,
            ElapsedSeconds: 0,
            ActivePhase: "idle",
            IndexedCodeFiles: 0,
            IndexedDesignNodes: 0,
            SynthesizedPlaybooks: zettels,
            CompletedDrills: 0,
            VerifiedGreenDrills: 0,
            PromotedExecutableRules: scorecard.PromotedRuleCount,
            RejectedCounterfactualRules: scorecard.RejectedPoisonedRuleCount,
            GraphBNodeCount: scorecard.KnotCount,
            GraphBEdgeCount: scorecard.EdgeCount,
            LatestCommitCid: scorecard.HeadMerkleCommitCid,
            TeacherModelUsed: null,
            Summary: $"Ready. Graph B holds {scorecard.KnotCount} knots, {scorecard.EdgeCount} synapses, {scorecard.PromotedRuleCount} promoted rules, and {zettels} Zettel-Knots.");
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
                SynthesizedPlaybooks: _coordinator.GetRegisteredZettels(brain).Count,
                CompletedDrills: 0,
                VerifiedGreenDrills: 0,
                PromotedExecutableRules: 0,
                RejectedCounterfactualRules: 0,
                GraphBNodeCount: _coordinator.ArenaFor(brain).NodeCount,
                GraphBEdgeCount: _coordinator.ArenaFor(brain).TotalEdgeCount,
                LatestCommitCid: _coordinator.ArenaFor(brain).LastMerkleCommitCid,
                TeacherModelUsed: null,
                Summary: $"Started {clampedMins}-minute universal Knot-GI Dojo session '{sessionId}'.");

            run.RunningTask = Task.Run(() => ExecuteSessionCoreAsync(brain, sessionId, request, run, TimeSpan.FromMinutes(clampedMins), sessionCts.Token), CancellationToken.None);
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
            catch (OperationCanceledException) { }
            catch (TimeoutException) { }
        }

        return run.LatestStatus;
    }

    public async Task<GiReadinessSnapshot> GetReadinessSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        await _coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var sc = _coordinator.GetReadinessScorecard(brain);
        var arena = _coordinator.ArenaFor(brain);
        var zettels = _coordinator.GetRegisteredZettels(brain);
        return new GiReadinessSnapshot(
            sc.BrainId,
            sc.KnotCount,
            sc.EdgeCount,
            sc.ConsolidatedPatternCount,
            sc.PromotedRuleCount,
            sc.RejectedPoisonedRuleCount,
            zettels.Count,
            sc.System1FastPathHits,
            sc.System2TeacherEscalations,
            sc.System1OffloadPercent,
            sc.LastFastPathLatencyMs,
            sc.HeadMerkleCommitCid,
            [.. arena.Rules.Keys.OrderBy(static k => k, StringComparer.Ordinal)],
            [.. zettels.Select(static z => z.KnotId).OrderBy(static k => k, StringComparer.Ordinal)]);
    }

    public async Task<GiReadinessSnapshot> ConsolidateNowAsync(BrainId brain, CancellationToken ct = default)
    {
        await _coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        _ = await _coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes: 2, ct: ct).ConfigureAwait(false);
        return await GetReadinessSnapshotAsync(brain, ct).ConfigureAwait(false);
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
        var indexedFiles = 0;
        var distilledZettels = 0;
        var completedCycles = 0;
        var verifiedCycles = 0;
        var promotedRulesTotal = 0;
        var rejectedRulesTotal = 0;
        string? latestCommitCid = null;
        string? teacherModelName = null;

        await _coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var watermarks = LoadWatermarks(brain);

        void PublishStatus(string state, string phase, string summary)
        {
            var arena = _coordinator.ArenaFor(brain);
            run.LatestStatus = new GiDojoSessionStatus(
                SessionId: sessionId,
                State: state,
                RequestedMinutes: clampedMinutes,
                ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
                ActivePhase: phase,
                IndexedCodeFiles: indexedFiles,
                IndexedDesignNodes: 0,
                SynthesizedPlaybooks: _coordinator.GetRegisteredZettels(brain).Count,
                CompletedDrills: completedCycles,
                VerifiedGreenDrills: verifiedCycles,
                PromotedExecutableRules: promotedRulesTotal,
                RejectedCounterfactualRules: rejectedRulesTotal,
                GraphBNodeCount: arena.NodeCount,
                GraphBEdgeCount: arena.TotalEdgeCount,
                LatestCommitCid: latestCommitCid ?? arena.LastMerkleCommitCid,
                TeacherModelUsed: teacherModelName,
                Summary: summary);
        }

        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(maxWallClock);
        var sessionCt = budgetCts.Token;
        var finalState = "completed";

        try
        {
            var targetRoots = ResolveTargetRoots(request);

            // Stage A: 0-Token Universal CAS + Structural + Compass Ingestion
            PublishStatus("running", "stage-a-cas-ingestion", "Ingesting target files into content-addressed Knots and structural ties.");
            var ingestedSamples = new List<(string RelPath, string Preview)>();
            foreach (var root in targetRoots)
            {
                if (sessionCt.IsCancellationRequested || sw.Elapsed >= maxWallClock * 0.60)
                {
                    break;
                }

                var (added, samples) = await IngestDirectoryUniversalAsync(brain, root, request.FocusTopic, watermarks, sessionCt).ConfigureAwait(false);
                indexedFiles += added;
                ingestedSamples.AddRange(samples);
            }

            // Non-destructive -1.0f inhibition for any watermarked files that were deleted from disk
            await InhibitDeletedFilesAsync(brain, targetRoots, watermarks, sessionCt).ConfigureAwait(false);

            // Stage B: System-2 Teacher Exploration & STE-100 Zettel-Knot Distillation
            if (request.UseTeacherModel && !sessionCt.IsCancellationRequested && sw.Elapsed < maxWallClock * 0.90)
            {
                PublishStatus("running", "stage-b-teacher-distillation", "Distilling atomic Zettel-Knots in STE-100 phrasing via Teacher.");
                var teacher = await ResolveTeacherClientAsync(brain, sessionCt).ConfigureAwait(false);
                if (teacher.Client is not null)
                {
                    teacherModelName = teacher.ModelName;
                    var batch = ingestedSamples.Take(8).ToArray();
                    if (batch.Length > 0)
                    {
                        completedCycles++;
                        var distilled = await DistillAtomicZettelsWithTeacherAsync(brain, teacher.Client, batch, request.FocusTopic, sessionCt).ConfigureAwait(false);
                        distilledZettels += distilled;
                        if (distilled > 0)
                        {
                            verifiedCycles++;
                        }
                    }
                }
            }

            // Sleep Consolidation: Real-Arena 32-Foil Verification + CSR Compaction + Merkle Commit
            PublishStatus("running", "sleep-consolidation", "Running 32-foil counterfactual verification and sealing Merkle snapshot.");
            var report = await _coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes: 2, ct: ct).ConfigureAwait(false);
            promotedRulesTotal += report.PromotedExecutableRules;
            rejectedRulesTotal += report.RejectedCandidateRules;
            latestCommitCid = report.CommitCid ?? latestCommitCid;
            SaveWatermarks(brain, watermarks);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            finalState = "stopped";
            SaveWatermarks(brain, watermarks);
        }
        catch (OperationCanceledException)
        {
            finalState = "completed";
            var report = await _coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes: 2, ct: CancellationToken.None).ConfigureAwait(false);
            promotedRulesTotal += report.PromotedExecutableRules;
            rejectedRulesTotal += report.RejectedCandidateRules;
            latestCommitCid = report.CommitCid ?? latestCommitCid;
            SaveWatermarks(brain, watermarks);
        }
        catch (Exception ex)
        {
            finalState = "failed";
            _logger.LogWarning(ex, "Knot-GI Dojo session {SessionId} failed.", sessionId);
            PublishStatus(finalState, "error", $"Dojo session failed: {ex.Message}");
            return run.LatestStatus;
        }

        sw.Stop();
        var totalZettels = _coordinator.GetRegisteredZettels(brain).Count;
        var summary = $"Knot-GI Dojo {finalState} in {sw.Elapsed.TotalSeconds:F1}s: indexed {indexedFiles} files, distilled {distilledZettels} Zettel-Knots ({totalZettels} total), {promotedRulesTotal} promoted rules.";
        PublishStatus(finalState, "done", summary);
        return run.LatestStatus;
    }

    private async Task<(int AddedCount, List<(string RelPath, string Preview)> Samples)> IngestDirectoryUniversalAsync(
        BrainId brain,
        string rootDir,
        string? focusTopic,
        Dictionary<string, string> watermarks,
        CancellationToken ct)
    {
        if (!Directory.Exists(rootDir))
        {
            return (0, []);
        }

        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var arena = _coordinator.ArenaFor(brain);
        var vectorBatch = new List<VectorCompassEntry>(64);
        var graphNodes = new List<GraphNodeRecord>(64);
        var graphEdges = new List<GraphEdgeRecord>(128);
        var samples = new List<(string RelPath, string Preview)>(16);
        var added = 0;

        foreach (var file in EnumerateFilesSafe(rootDir))
        {
            ct.ThrowIfCancellationRequested();
            if (BinaryExtensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            var relPath = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            if (!string.IsNullOrWhiteSpace(focusTopic) && !relPath.Contains(focusTopic, StringComparison.OrdinalIgnoreCase) && added >= 64)
            {
                continue;
            }

            byte[] rawBytes;
            try
            {
                var info = new FileInfo(file);
                if (info.Length == 0 || info.Length > 512 * 1024)
                {
                    continue;
                }

                rawBytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                continue;
            }

            var sha256 = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
            if (watermarks.TryGetValue(relPath, out var existingSha) && string.Equals(existingSha, sha256, StringComparison.Ordinal))
            {
                continue;
            }

            var text = Encoding.UTF8.GetString(rawBytes);
            var preview = text.Length <= 600 ? text : text[..600];
            var refKnotId = $"ref:{relPath}";
            var casKnotId = $"cas:{sha256[..16]}";

            var tokens = ConceptTokenizer.ExtractStructuralTokens($"{relPath} {preview}").Take(12).ToArray();
            var tiedKnots = tokens.Select(static t => $"knot:{t}").Append(casKnotId).ToArray();

            var dirSeg = Path.GetDirectoryName(relPath)?.Replace('\\', '/');
            var anchor = string.IsNullOrWhiteSpace(dirSeg) ? "root" : dirSeg;
            var vec = HybridMemoryEmbedder.LocalDeterministicEmbed($"{relPath}\n{preview}");

            _ = arena.EnsureKnot(refKnotId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "structural_ref", anchor: relPath);
            _ = arena.EnsureKnot(casKnotId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "cas_sha256", anchor: sha256);
            arena.UpsertSynapse(refKnotId, casKnotId, 0.94f, bidirectional: true);

            foreach (var tied in tiedKnots)
            {
                arena.UpsertSynapse(tied, refKnotId, 0.72f, bidirectional: true);
            }

            var ctxRay = new ContextKnot($"ctx:ingest:{nowMs}:{relPath.GetHashCode():x8}", nowMs, "file", anchor);
            _ = arena.BindContextRay(ctxRay, tiedKnots.Append(refKnotId), rayWeight: 0.70f);

            vectorBatch.Add(new VectorCompassEntry(refKnotId, "knot_ref", relPath, preview, vec, nowMs));
            graphNodes.Add(new GraphNodeRecord(refKnotId, ["StructuralRef"], new Dictionary<string, object?> { ["path"] = relPath, ["sha256"] = sha256 }));
            foreach (var tied in tiedKnots)
            {
                graphEdges.Add(new GraphEdgeRecord(tied, refKnotId, "TIED_TO", 0.72f, nowMs));
            }

            if (samples.Count < 16)
            {
                samples.Add((relPath, preview));
            }

            watermarks[relPath] = sha256;
            added++;

            if (vectorBatch.Count >= 64)
            {
                await FlushBatchAsync(brain, vectorBatch, graphNodes, graphEdges, ct).ConfigureAwait(false);
            }
        }

        if (vectorBatch.Count > 0)
        {
            await FlushBatchAsync(brain, vectorBatch, graphNodes, graphEdges, ct).ConfigureAwait(false);
        }

        return (added, samples);
    }

    private async Task InhibitDeletedFilesAsync(
        BrainId brain,
        IReadOnlyList<string> roots,
        Dictionary<string, string> watermarks,
        CancellationToken ct)
    {
        if (roots.Count == 0 || watermarks.Count == 0)
        {
            return;
        }

        var retired = new List<string>();
        foreach (var relPath in watermarks.Keys.ToArray())
        {
            var exists = roots.Any(r => File.Exists(Path.Combine(r, relPath.Replace('/', Path.DirectorySeparatorChar))));
            if (!exists)
            {
                retired.Add($"ref:{relPath}");
                watermarks.Remove(relPath);
            }
        }

        if (retired.Count > 0)
        {
            _ = await _coordinator.InhibitKnotAsync(
                brain,
                new KnotInhibition("ctx:dojo_deleted", [.. retired], -1.0f, "deleted_from_disk"),
                ct).ConfigureAwait(false);
        }
    }

    private async Task<int> DistillAtomicZettelsWithTeacherAsync(
        BrainId brain,
        IChatClient teacher,
        IReadOnlyList<(string RelPath, string Preview)> samples,
        string? focusTopic,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are distilling atomic Zettel-Knots from raw files in ASD-STE100 English.");
        sb.AppendLine("Rules: 1 atomic concept per item, active voice, <= 20 words, one term per concept, zero filler.");
        if (!string.IsNullOrWhiteSpace(focusTopic))
        {
            sb.AppendLine($"Focus topic: {focusTopic}");
        }

        sb.AppendLine("Return ONLY JSON array: [{\"knotId\":\"zettel:...\",\"summary\":\"...\",\"tiedTokens\":[\"...\"],\"refPath\":\"...\"}]");
        foreach (var (relPath, preview) in samples)
        {
            sb.AppendLine($"--- {relPath} ---");
            sb.AppendLine(preview);
        }

        try
        {
            var resp = await teacher.GetResponseAsync([new ChatMessage(ChatRole.User, sb.ToString())], cancellationToken: ct).ConfigureAwait(false);
            var raw = resp.Text?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return 0;
            }

            var start = raw.IndexOf('[');
            var end = raw.LastIndexOf(']');
            if (start < 0 || end <= start)
            {
                return 0;
            }

            using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
            var count = 0;
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                var knotId = elem.TryGetProperty("knotId", out var kEl) ? kEl.GetString() : null;
                var summary = elem.TryGetProperty("summary", out var sEl) ? sEl.GetString() : null;
                var refPath = elem.TryGetProperty("refPath", out var rEl) ? rEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(knotId) || string.IsNullOrWhiteSpace(summary))
                {
                    continue;
                }

                var tied = new List<string>();
                if (!string.IsNullOrWhiteSpace(refPath))
                {
                    tied.Add($"ref:{refPath}");
                }

                if (elem.TryGetProperty("tiedTokens", out var tArr) && tArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in tArr.EnumerateArray())
                    {
                        var tv = t.GetString();
                        if (!string.IsNullOrWhiteSpace(tv))
                        {
                            tied.Add($"knot:{tv.Trim().ToLowerInvariant()}");
                        }
                    }
                }

                _ = await _coordinator.ObserveKnotAsync(
                    brain,
                    new KnotObservation(
                        PrimaryKnotId: knotId.Trim(),
                        Modality: KnotModality.Text,
                        ContentCasSha256: null,
                        EnvironmentAnchor: "dojo/teacher",
                        TiedKnotIds: [.. tied.Distinct(StringComparer.Ordinal)],
                        OutcomeScore: 1.05f,
                        Summary: summary.Trim()),
                    ct).ConfigureAwait(false);
                count++;
            }

            return count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Teacher Zettel-Knot distillation skipped.");
            return 0;
        }
    }

    private async Task FlushBatchAsync(
        BrainId brain,
        List<VectorCompassEntry> vectorBatch,
        List<GraphNodeRecord> graphNodes,
        List<GraphEdgeRecord> graphEdges,
        CancellationToken ct)
    {
        if (_vectorStore is not null && vectorBatch.Count > 0)
        {
            await _vectorStore.UpsertBatchAsync(brain, "gi_dojo_files", vectorBatch, ct).ConfigureAwait(false);
        }

        if (_graphStore is not null && (graphNodes.Count > 0 || graphEdges.Count > 0))
        {
            await _graphStore.UpsertGraphBatchAsync(brain, graphNodes, graphEdges, ct).ConfigureAwait(false);
        }

        vectorBatch.Clear();
        graphNodes.Clear();
        graphEdges.Clear();
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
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
                if (!SkippedDirectories.Contains(Path.GetFileName(sub)))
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

            foreach (var f in files)
            {
                yield return f;
            }
        }
    }

    private static List<string> ResolveTargetRoots(GiDojoSessionRequest request)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.RepositoryPath) && Directory.Exists(request.RepositoryPath))
        {
            roots.Add(Path.GetFullPath(request.RepositoryPath));
        }

        if (!string.IsNullOrWhiteSpace(request.DesignDirectoryPath) && Directory.Exists(request.DesignDirectoryPath))
        {
            var full = Path.GetFullPath(request.DesignDirectoryPath);
            if (!roots.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                roots.Add(full);
            }
        }

        if (roots.Count == 0)
        {
            var cwd = Directory.GetCurrentDirectory();
            if (Directory.Exists(cwd))
            {
                roots.Add(cwd);
            }
        }

        return roots;
    }

    private async Task<(IChatClient? Client, string? ModelName)> ResolveTeacherClientAsync(BrainId brain, CancellationToken ct)
    {
        if (_services.GetService<ModelCatalog>() is { } catalog)
        {
            try
            {
                var role = await catalog.ResolveRoleClientAsync(brain, ModelRole.Fast, requiresTools: false, invokesTools: false, ct: ct).ConfigureAwait(false);
                return (role.Client, "ModelRole.Fast");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "ModelCatalog Fast teacher unavailable in InoGiDojoService; falling back to IChatClient.");
            }
        }

        var direct = _services.GetService<IChatClient>();
        return direct is not null ? (direct, "IChatClient") : (null, null);
    }

    private Dictionary<string, string> LoadWatermarks(BrainId brain)
    {
        var path = GetWatermarkPath(brain);
        if (!File.Exists(path))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.DictionaryStringString)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveWatermarks(BrainId brain, Dictionary<string, string> watermarks)
    {
        try
        {
            var path = GetWatermarkPath(brain);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(watermarks, ResonanceCheckpointJsonContext.Default.DictionaryStringString);
            File.WriteAllText(path, json);
        }
        catch (IOException)
        {
        }
    }

    private string GetWatermarkPath(BrainId brain)
        => Path.Combine(_sovereignHome.RootPath, "brains", NormalizeBrain(brain), "gi-dojo-watermarks.json");

    private static int ClampDurationMinutes(int requested)
        => requested switch
        {
            <= 2 => 2,
            <= 5 => 5,
            <= 10 => 10,
            <= 15 => 15,
            _ => 30,
        };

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
