using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static partial class KnotSourceIngestionPipeline
{
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp", ".mp3", ".wav", ".ogg", ".mp4", ".webm",
        ".zip", ".tar", ".gz", ".7z", ".exe", ".dll", ".so", ".dylib", ".pdb", ".woff", ".woff2", ".ttf", ".pdf",
    };

    public static async Task<GiSourceIngestionOutcome> IngestDirectoryAsync(
        IBrainMindHost mind, BrainId brain, string rootPath, string? focusTopic, int maxFiles,
        IChatClient? teacherClient, SovereignHome? sovereignHome, IBrainVectorStore? vectorStore, IBrainGraphStore? graphStore,
        TimeProvider clock, ILogger? logger, Func<int, Task>? onProgress = null, CancellationToken ct = default)
    {
        await mind.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var resolvedRoot = string.IsNullOrWhiteSpace(rootPath) ? Directory.GetCurrentDirectory() : Path.GetFullPath(rootPath);
        if (!Directory.Exists(resolvedRoot))
        {
            return new GiSourceIngestionOutcome(null, 0, 0, 0, (await mind.ArenaFor(brain).ConfigureAwait(false)).LastMerkleCommitCid, $"Directory not found: {resolvedRoot}");
        }

        var watermarks = LoadWatermarks(sovereignHome, brain, logger);
        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        var (indexedFiles, samples) = await ScanAndIndexFilesAsync(brain, arena, resolvedRoot, focusTopic, Math.Clamp(maxFiles, 1, 4096), watermarks, vectorStore, graphStore, clock.GetUtcNow().ToUnixTimeMilliseconds(), onProgress, ct).ConfigureAwait(false);
        await InhibitDeletedFilesAsync(mind, brain, resolvedRoot, watermarks, ct).ConfigureAwait(false);

        var distilledZettels = await KnotSourceTeacherDistiller.DistillAsync(mind, brain, teacherClient, samples, focusTopic, logger, ct).ConfigureAwait(false);
        var report = await mind.RunSleepConsolidationAsync(brain, 2, ct: ct).ConfigureAwait(false);
        SaveWatermarks(sovereignHome, brain, watermarks, logger);
        return new GiSourceIngestionOutcome(null, indexedFiles, distilledZettels, report.PromotedExecutableRules, report.CommitCid, $"Ingested {indexedFiles} files from '{resolvedRoot}', distilled {distilledZettels} STE-100 Zettel-Knots, promoted {report.PromotedExecutableRules} rules.");
    }

    internal static int ScoreSampleForTeacherDistillation(string relPath, string? focusTopic = null)
        => KnotSourceTeacherDistiller.ScoreSampleForTeacherDistillation(relPath, focusTopic);

    private static async Task<(int Indexed, List<(string RelPath, string Preview, int Score)> Samples)> ScanAndIndexFilesAsync(
        BrainId brain, ResonanceArena arena, string resolvedRoot, string? focusTopic, int cap, Dictionary<string, string> watermarks,
        IBrainVectorStore? vectorStore, IBrainGraphStore? graphStore, long nowMs, Func<int, Task>? onProgress, CancellationToken ct)
    {
        var vectorBatch = new List<VectorCompassEntry>(64);
        var graphNodes = new List<GraphNodeRecord>(64);
        var graphEdges = new List<GraphEdgeRecord>(128);
        var samples = new List<(string RelPath, string Preview, int Score)>(32);
        var indexed = 0;

        foreach (var file in WorkspaceSourceWalker.EnumerateFiles(resolvedRoot, maxDepth: 16, maxFiles: cap * 4, ct))
        {
            if (indexed >= cap) { break; }
            if (BinaryExtensions.Contains(Path.GetExtension(file))) { continue; }
            var relPath = Path.GetRelativePath(resolvedRoot, file).Replace('\\', '/');
            if (!string.IsNullOrWhiteSpace(focusTopic) && !relPath.Contains(focusTopic, StringComparison.OrdinalIgnoreCase) && indexed >= 64) { continue; }
            if (!await TryIndexSingleFileAsync(brain, arena, file, relPath, focusTopic, watermarks, vectorBatch, graphNodes, graphEdges, samples, nowMs, ct).ConfigureAwait(false)) { continue; }

            indexed++;
            if (vectorBatch.Count >= 64)
            {
                await FlushBatchAsync(brain, vectorStore, graphStore, vectorBatch, graphNodes, graphEdges, ct).ConfigureAwait(false);
                if (onProgress is not null) { await onProgress(indexed).ConfigureAwait(false); }
            }
        }

        if (vectorBatch.Count > 0) { await FlushBatchAsync(brain, vectorStore, graphStore, vectorBatch, graphNodes, graphEdges, ct).ConfigureAwait(false); }
        return (indexed, samples);
    }

    private static async Task<bool> TryIndexSingleFileAsync(
        BrainId brain, ResonanceArena arena, string file, string relPath, string? focusTopic, Dictionary<string, string> watermarks,
        List<VectorCompassEntry> vectorBatch, List<GraphNodeRecord> graphNodes, List<GraphEdgeRecord> graphEdges,
        List<(string RelPath, string Preview, int Score)> samples, long nowMs, CancellationToken ct)
    {
        var raw = await TryReadBoundedBytesAsync(file, ct).ConfigureAwait(false);
        if (raw is null) { return false; }
        var sha = Convert.ToHexStringLower(SHA256.HashData(raw));
        if (watermarks.TryGetValue(relPath, out var existingSha) && string.Equals(existingSha, sha, StringComparison.Ordinal)) { return false; }

        var text = Encoding.UTF8.GetString(raw);
        var preview = text.Length <= 600 ? text : text[..600];
        if (new OsKnowledgeIngestor().IsBlockedByVaultOrPiiGate(new KnowledgeEnvelope(brain.Value, $"ref:{relPath}", "knot_source", "gi_source_code", relPath, preview, DateTimeOffset.FromUnixTimeMilliseconds(nowMs), sha), out _)) { return false; }

        WireFileKnots(arena, relPath, preview, sha, nowMs, vectorBatch, graphNodes, graphEdges);
        var score = KnotSourceTeacherDistiller.ScoreSampleForTeacherDistillation(relPath, focusTopic);
        if (score > 0) { KnotSourceTeacherDistiller.UpsertTopSample(samples, (relPath, preview, score), 12); }
        watermarks[relPath] = sha;
        return true;
    }

    private static void WireFileKnots(
        ResonanceArena arena, string relPath, string preview, string sha256, long nowMs,
        List<VectorCompassEntry> vectorBatch, List<GraphNodeRecord> graphNodes, List<GraphEdgeRecord> graphEdges)
    {
        var refKnotId = $"ref:{relPath}";
        var casKnotId = $"cas:{sha256[..16]}";
        var tiedKnots = ConceptTokenizer.ExtractStructuralTokens($"{relPath} {preview}").Take(12).Select(static t => $"knot:{t}").Append(casKnotId).ToArray();
        var anchor = Path.GetDirectoryName(relPath)?.Replace('\\', '/');
        anchor = string.IsNullOrWhiteSpace(anchor) ? "root" : anchor;

        _ = arena.EnsureKnot(refKnotId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "structural_ref", anchor: relPath);
        _ = arena.EnsureKnot(casKnotId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "cas_sha256", anchor: sha256);
        arena.UpsertSynapse(refKnotId, casKnotId, 0.94f, bidirectional: true);
        foreach (var tied in tiedKnots) { arena.UpsertSynapse(tied, refKnotId, 0.72f, bidirectional: true); }
        _ = arena.BindContextRay(new ContextKnot($"ctx:ingest:{nowMs}:{relPath.GetHashCode():x8}", nowMs, "file", anchor), tiedKnots.Append(refKnotId), rayWeight: 0.70f);

        vectorBatch.Add(new VectorCompassEntry(refKnotId, "knot_ref", relPath, preview, HybridMemoryEmbedder.LocalDeterministicEmbed($"{relPath}\n{preview}"), nowMs));
        graphNodes.Add(new GraphNodeRecord(refKnotId, ["StructuralRef"], new Dictionary<string, object?> { ["path"] = relPath, ["sha256"] = sha256 }));
        foreach (var tied in tiedKnots) { graphEdges.Add(new GraphEdgeRecord(tied, refKnotId, "TIED_TO", 0.72f, nowMs)); }
    }

    private static async Task<byte[]?> TryReadBoundedBytesAsync(string file, CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(file);
            return info.Length == 0 || info.Length > 512 * 1024 ? null : await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task InhibitDeletedFilesAsync(IBrainMindHost mind, BrainId brain, string resolvedRoot, Dictionary<string, string> watermarks, CancellationToken ct)
    {
        var retired = new List<string>();
        foreach (var relPath in watermarks.Keys.ToArray())
        {
            if (!File.Exists(Path.Combine(resolvedRoot, relPath.Replace('/', Path.DirectorySeparatorChar))))
            { retired.Add($"ref:{relPath}"); watermarks.Remove(relPath); }
        }

        if (retired.Count > 0) { _ = await mind.InhibitKnotAsync(brain, new KnotInhibition("ctx:ingest_deleted", [.. retired], -1.0f, "deleted_from_disk"), ct).ConfigureAwait(false); }
    }

    private static async Task FlushBatchAsync(
        BrainId brain, IBrainVectorStore? vectorStore, IBrainGraphStore? graphStore,
        List<VectorCompassEntry> vectorBatch, List<GraphNodeRecord> graphNodes, List<GraphEdgeRecord> graphEdges, CancellationToken ct)
    {
        if (vectorStore is not null && vectorBatch.Count > 0) { await vectorStore.UpsertBatchAsync(brain, "gi_ingest_files", vectorBatch, ct).ConfigureAwait(false); }
        if (graphStore is not null && (graphNodes.Count > 0 || graphEdges.Count > 0)) { await graphStore.UpsertGraphBatchAsync(brain, graphNodes, graphEdges, ct).ConfigureAwait(false); }
        vectorBatch.Clear();
        graphNodes.Clear();
        graphEdges.Clear();
    }

    private static Dictionary<string, string> LoadWatermarks(SovereignHome? home, BrainId brain, ILogger? logger)
    {
        if (home is null || home.IsInMemory) { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        var path = GetWatermarkPath(home, brain);
        if (!File.Exists(path)) { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        try { return JsonSerializer.Deserialize(File.ReadAllText(path), ResonanceCheckpointJsonContext.Default.DictionaryStringString) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            if (logger is not null) { WatermarkLoadSkipped(logger, ex, path); }
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void SaveWatermarks(SovereignHome? home, BrainId brain, Dictionary<string, string> watermarks, ILogger? logger)
    {
        if (home is null || home.IsInMemory) { return; }
        var path = GetWatermarkPath(home, brain);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(watermarks, ResonanceCheckpointJsonContext.Default.DictionaryStringString));
        }
        catch (IOException ex)
        {
            if (logger is not null) { WatermarkSaveSkipped(logger, ex, path); }
        }
    }

    private static string GetWatermarkPath(SovereignHome home, BrainId brain)
        => Path.Combine(home.RootPath, "brains", string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value, "gi-ingest-watermarks.json");

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed loading ingestion watermark file '{Path}'.")]
    private static partial void WatermarkLoadSkipped(ILogger logger, Exception ex, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed saving ingestion watermark file '{Path}'.")]
    private static partial void WatermarkSaveSkipped(ILogger logger, Exception ex, string path);
}
