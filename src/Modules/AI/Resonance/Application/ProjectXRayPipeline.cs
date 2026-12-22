using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Graph;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.State;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static class ProjectXRayPipeline
{
    public static async Task<GiProjectXRayOutcome> ExecuteSkeletonPassAsync(
        IBrainMindHost mind, BrainId brain, string rootPath, string? projectGoal, string workId,
        IBrainVectorStore? vectorStore, IBrainGraphStore? graphStore, TimeProvider clock, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        var resolvedRoot = Path.GetFullPath(rootPath.Trim());
        if (!Directory.Exists(resolvedRoot)) { throw new DirectoryNotFoundException($"Project root '{resolvedRoot}' does not exist."); }

        await mind.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var slug = SanitizeSlug(Path.GetFileName(resolvedRoot.TrimEnd('\\', '/')));
        var projectKnotId = $"project:{slug}";
        var stacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var topModules = CollectTopModules(resolvedRoot);
        var skeletonFiles = CollectSkeletonFiles(resolvedRoot, stacks, maxCandidates: 48);
        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        _ = arena.EnsureKnot(projectKnotId, KnotKind.Abstraction, hierarchyLevel: 2, timestampUnixMs: nowMs, modality: "project_hub", anchor: slug);

        var (indexed, tiedRefs, vectorBatch, graphNodes, graphEdges) = await IndexSkeletonFilesAsync(resolvedRoot, projectKnotId, arena, skeletonFiles, nowMs, ct).ConfigureAwait(false);
        if (vectorStore is not null && vectorBatch.Count > 0) { await vectorStore.UpsertBatchAsync(brain, "gi_ingest_files", vectorBatch, ct).ConfigureAwait(false); }
        if (graphStore is not null && (graphNodes.Count > 0 || graphEdges.Count > 0)) { await graphStore.UpsertGraphBatchAsync(brain, graphNodes, graphEdges, ct).ConfigureAwait(false); }

        var detectedStacks = stacks.Count > 0 ? stacks.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToArray() : ["polyglot"];
        var modulesArr = topModules.Take(12).ToArray();
        var summary = BuildSkeletonSummary(slug, resolvedRoot, projectGoal, detectedStacks, modulesArr, indexed);
        var goalTokens = ConceptTokenizer.ExtractStructuralTokens($"{slug} {string.Join(' ', detectedStacks)} {string.Join(' ', modulesArr)} {projectGoal}").Take(12).Select(static t => $"knot:{t}");

        _ = await mind.ObserveKnotAsync(brain, new KnotObservation(
            $"zettel:project-{slug}-skeleton", KnotModality.StablePattern, null, $"project/{slug}",
            [projectKnotId, .. tiedRefs, .. goalTokens], OutcomeScore: 1.18f, Summary: summary), ct).ConfigureAwait(false);
        return new GiProjectXRayOutcome(workId, projectKnotId, detectedStacks, modulesArr, indexed, false, summary);
    }

    public static void LaunchBackgroundDeepDistillation(
        IBrainMindHost mind, BrainId brain, string rootPath, string? projectGoal, int maxFiles,
        IChatClient? teacherClient, SovereignHome? home, IOrchestrator? orchestrator, string? workId, ILogger logger)
        => ProjectXRayDistillation.LaunchBackgroundDeepDistillation(mind, brain, rootPath, projectGoal, maxFiles, teacherClient, home, orchestrator, workId, logger);

    public static Task<GiExportedExpertisePack> ExportSanitizedExpertiseAsync(
        IBrainMindHost mind, BrainId brain, string? domainPrefix, float minQualityScore, TimeProvider clock)
        => ProjectXRayDistillation.ExportSanitizedExpertiseAsync(mind, brain, domainPrefix, minQualityScore, clock);

    private static SortedSet<string> CollectTopModules(string resolvedRoot)
    {
        var topModules = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        AddImmediateDirs(resolvedRoot, string.Empty, topModules);
        var srcDir = Path.Combine(resolvedRoot, "src");
        if (Directory.Exists(srcDir)) { AddImmediateDirs(srcDir, "src/", topModules); }
        return topModules;
    }

    private static void AddImmediateDirs(string dir, string prefix, SortedSet<string> target)
    {
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(sub);
            if (!name.StartsWith('.') && !WorkspaceSourceWalker.IgnoredDirectories.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(prefix + name);
            }
        }
    }

    private static async Task<(int Indexed, List<string> TiedRefs, List<VectorCompassEntry> Vectors, List<GraphNodeRecord> Nodes, List<GraphEdgeRecord> Edges)> IndexSkeletonFilesAsync(
        string resolvedRoot, string projectKnotId, ResonanceArena arena, List<string> skeletonFiles, long nowMs, CancellationToken ct)
    {
        var vectorBatch = new List<VectorCompassEntry>(skeletonFiles.Count);
        var graphNodes = new List<GraphNodeRecord>(skeletonFiles.Count);
        var graphEdges = new List<GraphEdgeRecord>(skeletonFiles.Count * 4);
        var tiedRefs = new List<string>(24);
        var indexed = 0;

        foreach (var file in skeletonFiles)
        {
            ct.ThrowIfCancellationRequested();
            if (await TryReadPreviewAsync(resolvedRoot, file, ct).ConfigureAwait(false) is not { } item) { continue; }
            var refId = $"ref:{item.RelPath}";
            var casId = $"cas:{item.Sha256[..16]}";
            _ = arena.EnsureKnot(refId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "structural_ref", anchor: item.RelPath);
            _ = arena.EnsureKnot(casId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "cas_sha256", anchor: item.Sha256);
            arena.UpsertSynapse(projectKnotId, refId, 0.84f, bidirectional: true);
            arena.UpsertSynapse(refId, casId, 0.94f, bidirectional: true);
            foreach (var tok in ConceptTokenizer.ExtractStructuralTokens($"{item.RelPath} {item.Preview}").Take(10).Select(static t => $"knot:{t}"))
            { arena.UpsertSynapse(tok, refId, 0.74f, bidirectional: true); }

            vectorBatch.Add(new VectorCompassEntry(refId, "knot_ref", item.RelPath, item.Preview, HybridMemoryEmbedder.LocalDeterministicEmbed($"{item.RelPath}\n{item.Preview}"), nowMs));
            graphNodes.Add(new GraphNodeRecord(refId, ["StructuralRef"], new Dictionary<string, object?> { ["path"] = item.RelPath, ["sha256"] = item.Sha256 }));
            graphEdges.Add(new GraphEdgeRecord(projectKnotId, refId, "CONTAINS_SKELETON_REF", 0.84f, nowMs));
            if (tiedRefs.Count < 16) { tiedRefs.Add(refId); }
            indexed++;
        }

        return (indexed, tiedRefs, vectorBatch, graphNodes, graphEdges);
    }

    private static async Task<(string RelPath, string Preview, string Sha256)?> TryReadPreviewAsync(string root, string file, CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length == 0 || info.Length > 512 * 1024) { return null; }
            var raw = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
            var sha = Convert.ToHexStringLower(SHA256.HashData(raw));
            var text = Encoding.UTF8.GetString(raw);
            return (Path.GetRelativePath(root, file).Replace('\\', '/'), text.Length <= 600 ? text : text[..600], sha);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static List<string> CollectSkeletonFiles(string root, HashSet<string> stacks, int maxCandidates)
    {
        var highPriority = new List<(string Path, int Priority)>();
        foreach (var file in WorkspaceSourceWalker.EnumerateFiles(root, maxDepth: 4, maxFiles: maxCandidates * 12))
        {
            var rel = Path.GetRelativePath(root, file);
            var depth = rel.Count(static c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(file);
            var ext = Path.GetExtension(name).ToLowerInvariant();
            DetectStack(name, ext, stacks);
            var prio = ScoreSkeletonPriority(name, ext, depth, file);
            if (prio > 0) { highPriority.Add((file, prio)); }
        }

        return [.. highPriority.OrderByDescending(static x => x.Priority).ThenBy(static x => x.Path.Length).Take(maxCandidates).Select(static x => x.Path)];
    }

    private static void DetectStack(string name, string ext, HashSet<string> stacks)
    {
        switch (ext)
        {
            case ".cs" or ".csproj" or ".slnx" or ".sln": stacks.Add("C#/.NET"); break;
            case ".dart": stacks.Add("Flutter/Dart"); break;
            case ".ts" or ".tsx": stacks.Add("TypeScript"); break;
            case ".rs": stacks.Add("Rust"); break;
            case ".py": stacks.Add("Python"); break;
            case ".go": stacks.Add("Go"); break;
        }

        if (name.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Flutter/Dart"); }
        else if (name.Equals("package.json", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Node/JS"); }
        else if (name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Rust"); }
        else if (name.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Python"); }
    }

    private static int ScoreSkeletonPriority(string name, string ext, int depth, string fullPath)
    {
        if (name.StartsWith('.')) { return 0; }
        if (name.Equals("CLAUDE.md", StringComparison.OrdinalIgnoreCase) || name.Equals("README.md", StringComparison.OrdinalIgnoreCase) || name.Equals("ARCHITECTURE.md", StringComparison.OrdinalIgnoreCase)) { return 100 - (depth * 5); }
        if (ext is ".slnx" or ".sln" || name.Equals("package.json", StringComparison.OrdinalIgnoreCase) || name.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase) || name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase) || name.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase)) { return 92 - (depth * 4); }
        if (ext == ".csproj") { return 78 - (depth * 3); }
        if (ext == ".cs")
        {
            if (fullPath.Contains("Contracts", StringComparison.OrdinalIgnoreCase)) { return 88 - (depth * 2); }
            if (name.StartsWith('I') && name.Length > 2 && char.IsUpper(name[1])) { return 84 - (depth * 2); }
            if (name.EndsWith("Module.cs", StringComparison.Ordinal) || name.Equals("Program.cs", StringComparison.Ordinal) || name.Equals("AppHost.cs", StringComparison.Ordinal)) { return 82 - (depth * 2); }
            if (name.EndsWith("Aggregate.cs", StringComparison.Ordinal) || name.EndsWith("Neuron.cs", StringComparison.Ordinal)) { return 72 - (depth * 2); }
        }

        if (ext is ".ts" or ".tsx" or ".dart" or ".rs" or ".py" or ".go")
        {
            return name is "main.dart" or "lib.rs" or "main.rs" or "index.ts" or "app.ts" or "__init__.py" or "main.go" ? 80 - (depth * 2) : 55 - (depth * 3);
        }

        return ext == ".md" && depth <= 2 ? 65 - (depth * 4) : 0;
    }

    private static string BuildSkeletonSummary(string slug, string root, string? projectGoal, string[] stacks, string[] modules, int indexed)
    {
        var branch = TryReadGitHeadBranch(root);
        var goalClause = string.IsNullOrWhiteSpace(projectGoal) ? string.Empty : $" Active goal: {projectGoal.Trim()}.";
        var branchClause = string.IsNullOrWhiteSpace(branch) ? string.Empty : $" Active branch: {branch}.";
        return $"Project '{slug}' uses {string.Join(", ", stacks)} across modules [{string.Join(", ", modules)}] ({indexed} skeleton files mapped).{branchClause}{goalClause}";
    }

    private static string? TryReadGitHeadBranch(string root)
    {
        try
        {
            var headFile = Path.Combine(root, ".git", "HEAD");
            if (!File.Exists(headFile)) { return null; }
            var line = File.ReadAllText(headFile).Trim();
            const string prefix = "ref: refs/heads/";
            return line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..] : line[..Math.Min(12, line.Length)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string SanitizeSlug(string raw)
    {
        var chars = raw.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(clean) ? "repo" : clean;
    }
}
