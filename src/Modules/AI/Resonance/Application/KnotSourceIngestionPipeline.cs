using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Stateless, domain-agnostic source ingestion pipeline (<c>Option A</c>):
/// walks any directory, hashes files into content-addressed Knots, inhibits deleted files with <c>-1.0f</c>,
/// optionally distills atomic STE-100 Zettel-Knots via a Teacher <see cref="IChatClient"/>, and runs Sleep Consolidation.
/// Zero <c>Task.Run</c>, zero bespoke job dictionaries—progress is tracked by Orleans <c>IWork</c>.
/// </summary>
internal static class KnotSourceIngestionPipeline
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

    public static async Task<GiSourceIngestionOutcome> IngestDirectoryAsync(
        BrainResonanceCoordinator coordinator,
        BrainId brain,
        string rootPath,
        string? focusTopic,
        int maxFiles,
        IChatClient? teacherClient,
        SovereignHome? sovereignHome,
        IBrainVectorStore? vectorStore,
        IBrainGraphStore? graphStore,
        TimeProvider clock,
        ILogger? logger,
        Func<int, Task>? onProgress = null,
        CancellationToken ct = default)
    {
        await coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var resolvedRoot = string.IsNullOrWhiteSpace(rootPath)
            ? Directory.GetCurrentDirectory()
            : Path.GetFullPath(rootPath);

        if (!Directory.Exists(resolvedRoot))
        {
            return new GiSourceIngestionOutcome(null, 0, 0, 0, coordinator.ArenaFor(brain).LastMerkleCommitCid, $"Directory not found: {resolvedRoot}");
        }

        var watermarks = LoadWatermarks(sovereignHome, brain);
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var arena = coordinator.ArenaFor(brain);
        var vectorBatch = new List<VectorCompassEntry>(64);
        var graphNodes = new List<GraphNodeRecord>(64);
        var graphEdges = new List<GraphEdgeRecord>(128);
        var candidateSamples = new List<(string RelPath, string Preview, int Score)>(32);
        var indexedFiles = 0;
        var cap = Math.Clamp(maxFiles, 1, 4096);

        foreach (var file in EnumerateFilesSafe(resolvedRoot))
        {
            ct.ThrowIfCancellationRequested();
            if (indexedFiles >= cap)
            {
                break;
            }

            if (BinaryExtensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            var relPath = Path.GetRelativePath(resolvedRoot, file).Replace('\\', '/');
            if (!string.IsNullOrWhiteSpace(focusTopic) && !relPath.Contains(focusTopic, StringComparison.OrdinalIgnoreCase) && indexedFiles >= 64)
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

            var sampleScore = ScoreSampleForTeacherDistillation(relPath, focusTopic);
            if (sampleScore > 0)
            {
                UpsertTopTeacherSample(candidateSamples, (relPath, preview, sampleScore), maxCapacity: 12);
            }

            watermarks[relPath] = sha256;
            indexedFiles++;

            if (vectorBatch.Count >= 64)
            {
                await FlushBatchAsync(brain, vectorStore, graphStore, vectorBatch, graphNodes, graphEdges, ct).ConfigureAwait(false);
                if (onProgress is not null)
                {
                    await onProgress(indexedFiles).ConfigureAwait(false);
                }
            }
        }

        if (vectorBatch.Count > 0)
        {
            await FlushBatchAsync(brain, vectorStore, graphStore, vectorBatch, graphNodes, graphEdges, ct).ConfigureAwait(false);
        }

        // Non-destructive -1.0f inhibition for any watermarked files deleted from disk
        var retired = new List<string>();
        foreach (var relPath in watermarks.Keys.ToArray())
        {
            var full = Path.Combine(resolvedRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                retired.Add($"ref:{relPath}");
                watermarks.Remove(relPath);
            }
        }

        if (retired.Count > 0)
        {
            _ = await coordinator.InhibitKnotAsync(
                brain,
                new KnotInhibition("ctx:ingest_deleted", [.. retired], -1.0f, "deleted_from_disk"),
                ct).ConfigureAwait(false);
        }

        var distilledZettels = 0;
        if (teacherClient is not null && candidateSamples.Count > 0)
        {
            var orderedSamples = candidateSamples
                .OrderByDescending(static s => s.Score)
                .ThenBy(static s => s.RelPath, StringComparer.Ordinal)
                .Select(static s => (s.RelPath, s.Preview))
                .ToArray();
            distilledZettels = await DistillAtomicZettelsWithTeacherAsync(coordinator, brain, teacherClient, orderedSamples, focusTopic, logger, ct).ConfigureAwait(false);
        }

        var report = await coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes: 2, ct: ct).ConfigureAwait(false);
        SaveWatermarks(sovereignHome, brain, watermarks);

        var summary = $"Ingested {indexedFiles} files from '{resolvedRoot}', distilled {distilledZettels} STE-100 Zettel-Knots, promoted {report.PromotedExecutableRules} rules.";
        return new GiSourceIngestionOutcome(null, indexedFiles, distilledZettels, report.PromotedExecutableRules, report.CommitCid, summary);
    }

    private static async Task<int> DistillAtomicZettelsWithTeacherAsync(
        BrainResonanceCoordinator coordinator,
        BrainId brain,
        IChatClient teacher,
        IReadOnlyList<(string RelPath, string Preview)> samples,
        string? focusTopic,
        ILogger? logger,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Distill atomic Zettel-Knots from raw files in ASD-STE100 English.");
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

                _ = await coordinator.ObserveKnotAsync(
                    brain,
                    new KnotObservation(
                        PrimaryKnotId: knotId.Trim(),
                        Modality: KnotModality.Text,
                        ContentCasSha256: null,
                        EnvironmentAnchor: "ingest/teacher",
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
            logger?.LogDebug(ex, "Teacher Zettel-Knot distillation skipped.");
            return 0;
        }
    }

    private static async Task FlushBatchAsync(
        BrainId brain,
        IBrainVectorStore? vectorStore,
        IBrainGraphStore? graphStore,
        List<VectorCompassEntry> vectorBatch,
        List<GraphNodeRecord> graphNodes,
        List<GraphEdgeRecord> graphEdges,
        CancellationToken ct)
    {
        if (vectorStore is not null && vectorBatch.Count > 0)
        {
            await vectorStore.UpsertBatchAsync(brain, "gi_ingest_files", vectorBatch, ct).ConfigureAwait(false);
        }

        if (graphStore is not null && (graphNodes.Count > 0 || graphEdges.Count > 0))
        {
            await graphStore.UpsertGraphBatchAsync(brain, graphNodes, graphEdges, ct).ConfigureAwait(false);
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
            try { subDirs = Directory.EnumerateDirectories(dir); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var sub in subDirs)
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(sub)))
                {
                    stack.Push(sub);
                }
            }

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var f in files)
            {
                yield return f;
            }
        }
    }

    private static Dictionary<string, string> LoadWatermarks(SovereignHome? home, BrainId brain)
    {
        if (home is null || home.IsInMemory)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var path = GetWatermarkPath(home, brain);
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

    private static void SaveWatermarks(SovereignHome? home, BrainId brain, Dictionary<string, string> watermarks)
    {
        if (home is null || home.IsInMemory)
        {
            return;
        }

        try
        {
            var path = GetWatermarkPath(home, brain);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(watermarks, ResonanceCheckpointJsonContext.Default.DictionaryStringString);
            File.WriteAllText(path, json);
        }
        catch (IOException)
        {
        }
    }

    internal static int ScoreSampleForTeacherDistillation(string relPath, string? focusTopic = null)
    {
        if (string.IsNullOrWhiteSpace(relPath))
        {
            return 0;
        }

        var fileName = Path.GetFileName(relPath);
        if (fileName.StartsWith('.'))
        {
            return 0;
        }

        var ext = Path.GetExtension(fileName);
        var score = ext.ToLowerInvariant() switch
        {
            ".cs" => 40,
            ".dart" => 28,
            ".feature" => 24,
            ".md" when string.Equals(fileName, "CLAUDE.md", StringComparison.OrdinalIgnoreCase) => 55,
            ".md" => 12,
            ".slnx" or ".csproj" => 10,
            _ => 4,
        };

        if (relPath.Contains("/Contracts/", StringComparison.OrdinalIgnoreCase))
        {
            score += 45;
        }

        if (fileName.EndsWith("Facts.cs", StringComparison.Ordinal)
            && relPath.Contains("Architecture", StringComparison.OrdinalIgnoreCase))
        {
            score += 42;
        }
        else if (fileName.EndsWith("Neuron.cs", StringComparison.Ordinal)
            || fileName.EndsWith("Aggregate.cs", StringComparison.Ordinal))
        {
            score += 35;
        }
        else if (fileName.StartsWith('I') && ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) && fileName.Length > 2 && char.IsUpper(fileName[1]))
        {
            score += 30;
        }

        if (!string.IsNullOrWhiteSpace(focusTopic) && relPath.Contains(focusTopic.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            score += 80;
        }

        return score;
    }

    private static void UpsertTopTeacherSample(
        List<(string RelPath, string Preview, int Score)> candidates,
        (string RelPath, string Preview, int Score) item,
        int maxCapacity)
    {
        if (candidates.Count < maxCapacity)
        {
            candidates.Add(item);
            return;
        }

        var minIndex = 0;
        var minScore = candidates[0].Score;
        for (var i = 1; i < candidates.Count; i++)
        {
            if (candidates[i].Score < minScore)
            {
                minScore = candidates[i].Score;
                minIndex = i;
            }
        }

        if (item.Score > minScore)
        {
            candidates[minIndex] = item;
        }
    }

    private static string GetWatermarkPath(SovereignHome home, BrainId brain)
        => Path.Combine(home.RootPath, "brains", string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value, "gi-ingest-watermarks.json");
}
