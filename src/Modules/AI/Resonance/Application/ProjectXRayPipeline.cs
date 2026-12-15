using System.Security.Cryptography;
using System.Text;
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
/// Two-Speed Project X-Ray &amp; Portable Expertise Packager:
/// <list type="number">
///   <item><b>Stage 1 (&lt; 5s, 0 LLM tokens)</b>: Scans manifests (<c>*.slnx</c>, <c>*.csproj</c>, <c>package.json</c>, <c>pubspec.yaml</c>, <c>Cargo.toml</c>, <c>pyproject.toml</c>), architecture docs (<c>README.md</c>, <c>CLAUDE.md</c>), key public contracts/interfaces, and <c>.git/HEAD</c> to wire an immediate <c>project:&lt;slug&gt;</c> topological skeleton + <c>[Ref Previews]</c>.</item>
///   <item><b>Stage 2 (Async <c>IWork</c>)</b>: Runs non-blocking deep file indexing &amp; System-2 Teacher STE-100 Zettel-Knot distillation outside the grain turn so Orleans 120s RPC limits are never hit.</item>
/// </list>
/// </summary>
internal static class ProjectXRayPipeline
{
    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", "bin", "obj", "artifacts", "node_modules", ".dart_tool", "build", "__pycache__", "target", ".next", "dist",
    };

    public static async Task<GiProjectXRayOutcome> ExecuteSkeletonPassAsync(
        IBrainMindHost mind,
        BrainId brain,
        string rootPath,
        string? projectGoal,
        string workId,
        IBrainVectorStore? vectorStore,
        IBrainGraphStore? graphStore,
        TimeProvider clock,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        var resolvedRoot = Path.GetFullPath(rootPath.Trim());
        if (!Directory.Exists(resolvedRoot))
        {
            throw new DirectoryNotFoundException($"Project root '{resolvedRoot}' does not exist.");
        }

        await mind.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var slug = SanitizeSlug(Path.GetFileName(resolvedRoot.TrimEnd('\\', '/')));
        var projectKnotId = $"project:{slug}";
        var stacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var topModules = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in Directory.EnumerateDirectories(resolvedRoot))
        {
            var name = Path.GetFileName(dir);
            if (!name.StartsWith('.') && !SkippedDirs.Contains(name))
            {
                topModules.Add(name);
            }
        }

        var srcDir = Path.Combine(resolvedRoot, "src");
        if (Directory.Exists(srcDir))
        {
            foreach (var sub in Directory.EnumerateDirectories(srcDir))
            {
                var subName = Path.GetFileName(sub);
                if (!subName.StartsWith('.') && !SkippedDirs.Contains(subName))
                {
                    topModules.Add($"src/{subName}");
                }
            }
        }

        var skeletonCandidates = CollectSkeletonFiles(resolvedRoot, stacks, maxCandidates: 48);
        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        _ = arena.EnsureKnot(projectKnotId, KnotKind.Abstraction, hierarchyLevel: 2, timestampUnixMs: nowMs, modality: "project_hub", anchor: slug);

        var vectorBatch = new List<VectorCompassEntry>(skeletonCandidates.Count);
        var graphNodes = new List<GraphNodeRecord>(skeletonCandidates.Count);
        var graphEdges = new List<GraphEdgeRecord>(skeletonCandidates.Count * 4);
        var indexed = 0;
        var tiedRefs = new List<string>(24);

        foreach (var file in skeletonCandidates)
        {
            ct.ThrowIfCancellationRequested();
            string relPath;
            string preview;
            string sha256;
            try
            {
                var info = new FileInfo(file);
                if (info.Length == 0 || info.Length > 512 * 1024)
                {
                    continue;
                }

                var raw = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
                sha256 = Convert.ToHexStringLower(SHA256.HashData(raw));
                var text = Encoding.UTF8.GetString(raw);
                preview = text.Length <= 600 ? text : text[..600];
                relPath = Path.GetRelativePath(resolvedRoot, file).Replace('\\', '/');
            }
            catch (IOException)
            {
                continue;
            }

            var refId = $"ref:{relPath}";
            var casId = $"cas:{sha256[..16]}";
            var tokens = ConceptTokenizer.ExtractStructuralTokens($"{relPath} {preview}").Take(10).Select(static t => $"knot:{t}").ToArray();

            _ = arena.EnsureKnot(refId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "structural_ref", anchor: relPath);
            _ = arena.EnsureKnot(casId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "cas_sha256", anchor: sha256);
            arena.UpsertSynapse(projectKnotId, refId, 0.84f, bidirectional: true);
            arena.UpsertSynapse(refId, casId, 0.94f, bidirectional: true);

            foreach (var tok in tokens)
            {
                arena.UpsertSynapse(tok, refId, 0.74f, bidirectional: true);
            }

            var vec = HybridMemoryEmbedder.LocalDeterministicEmbed($"{relPath}\n{preview}");
            vectorBatch.Add(new VectorCompassEntry(refId, "knot_ref", relPath, preview, vec, nowMs));
            graphNodes.Add(new GraphNodeRecord(refId, ["StructuralRef"], new Dictionary<string, object?> { ["path"] = relPath, ["sha256"] = sha256 }));
            graphEdges.Add(new GraphEdgeRecord(projectKnotId, refId, "CONTAINS_SKELETON_REF", 0.84f, nowMs));

            if (tiedRefs.Count < 16)
            {
                tiedRefs.Add(refId);
            }

            indexed++;
        }

        if (vectorStore is not null && vectorBatch.Count > 0)
        {
            await vectorStore.UpsertBatchAsync(brain, "gi_ingest_files", vectorBatch, ct).ConfigureAwait(false);
        }

        if (graphStore is not null && (graphNodes.Count > 0 || graphEdges.Count > 0))
        {
            await graphStore.UpsertGraphBatchAsync(brain, graphNodes, graphEdges, ct).ConfigureAwait(false);
        }

        var gitHeadBranch = TryReadGitHeadBranch(resolvedRoot);
        var detectedStacks = stacks.Count > 0 ? stacks.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToArray() : ["polyglot"];
        var modulesArr = topModules.Take(12).ToArray();
        var goalClause = string.IsNullOrWhiteSpace(projectGoal) ? string.Empty : $" Active goal: {projectGoal.Trim()}.";
        var branchClause = string.IsNullOrWhiteSpace(gitHeadBranch) ? string.Empty : $" Active branch: {gitHeadBranch}.";
        var summary = $"Project '{slug}' uses {string.Join(", ", detectedStacks)} across modules [{string.Join(", ", modulesArr)}] ({indexed} skeleton files mapped).{branchClause}{goalClause}";

        var goalTokens = ConceptTokenizer.ExtractStructuralTokens($"{slug} {string.Join(' ', detectedStacks)} {string.Join(' ', modulesArr)} {projectGoal}")
            .Take(12)
            .Select(static t => $"knot:{t}");

        _ = await mind.ObserveKnotAsync(
            brain,
            new KnotObservation(
                PrimaryKnotId: $"zettel:project-{slug}-skeleton",
                Modality: KnotModality.StablePattern,
                ContentCasSha256: null,
                EnvironmentAnchor: $"project/{slug}",
                TiedKnotIds: [projectKnotId, .. tiedRefs, .. goalTokens],
                OutcomeScore: 1.18f,
                Summary: summary),
            ct).ConfigureAwait(false);

        return new GiProjectXRayOutcome(
            WorkId: workId,
            ProjectKnotId: projectKnotId,
            DetectedStacks: detectedStacks,
            TopModules: modulesArr,
            SkeletonFilesIndexed: indexed,
            BackgroundDistillationQueued: false,
            SkeletonSummary: summary);
    }

    public static void LaunchBackgroundDeepDistillation(
        IBrainMindHost mind,
        BrainId brain,
        string rootPath,
        string? projectGoal,
        int maxFiles,
        IChatClient? teacherClient,
        SovereignHome? home,
        IWork? workProxy,
        string? workId,
        ILogger logger)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var outcome = await mind.IngestSourceAsync(
                    brain,
                    rootPath,
                    focusTopic: null,
                    maxFiles: Math.Clamp(maxFiles, 16, 1024),
                    teacherClient: teacherClient,
                    sovereignHome: home,
                    onProgress: workProxy is not null && workId is not null
                        ? async done => await workProxy.Advance(workId, done, done, CancellationToken.None).ConfigureAwait(false)
                        : null,
                    ct: CancellationToken.None).ConfigureAwait(false);
                _ = projectGoal;
                _ = outcome;
                if (workProxy is not null && workId is not null)
                {
                    await workProxy.Complete(workId, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Background Project X-Ray deep distillation failed for '{RootPath}'.", rootPath);
                if (workProxy is not null && workId is not null)
                {
                    try { await workProxy.Fail(workId, ex.Message, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception failEx) { logger.LogDebug(failEx, "Could not report failed X-Ray work {WorkId}.", workId); }
                }
            }
        });
    }

    public static async Task<GiExportedExpertisePack> ExportSanitizedExpertiseAsync(
        IBrainMindHost mind,
        BrainId brain,
        string? domainPrefix,
        float minQualityScore,
        TimeProvider clock)
    {
        var zettels = (await mind.GetRegisteredZettels(brain).ConfigureAwait(false))
            .Where(z => z.QualityScore >= minQualityScore)
            .Where(z => string.IsNullOrWhiteSpace(domainPrefix)
                || z.KnotId.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase)
                || z.EnvironmentAnchor.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase))
            .Where(static z => !ContainsPrivatePathOrConversationLeak(z.Summary))
            .Select(static z =>
            {
                var sanitizedSummary = SanitizeSummary(z.Summary);
                var extraTokens = ConceptTokenizer.ExtractStructuralTokens($"{z.KnotId} {sanitizedSummary}")
                    .Take(10)
                    .Select(static t => $"knot:{t}");
                var cleanTies = z.TiedKnotIds
                    .Where(static t => !t.StartsWith("ctx:", StringComparison.Ordinal) && !ContainsAbsoluteMachinePath(t))
                    .Concat(extraTokens)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                return new GiExportedZettel(
                    z.KnotId,
                    sanitizedSummary,
                    z.Modality,
                    SanitizeAnchor(z.EnvironmentAnchor),
                    cleanTies,
                    z.QualityScore);
            })
            .ToArray();

        var normalizedDomainToken = string.IsNullOrWhiteSpace(domainPrefix)
            ? null
            : (domainPrefix.StartsWith("zettel:", StringComparison.OrdinalIgnoreCase)
                ? domainPrefix["zettel:".Length..].Trim()
                : domainPrefix.Trim());
        var skillBundle = await mind.ExportPromotedSkillBundle(brain).ConfigureAwait(false);
        var rules = skillBundle.Rules
            .Where(static r => r.Rule.VerificationScore >= BrainResonanceCoordinator.DefaultGateMinVerificationScore)
            .Where(static r => !ContainsPrivatePathOrConversationLeak(r.Rule.CSharpExpressionSource))
            .Where(r => string.IsNullOrWhiteSpace(normalizedDomainToken)
                || r.Rule.RuleId.Contains(normalizedDomainToken, StringComparison.OrdinalIgnoreCase)
                || r.KnotAnchors.Any(a => a.Contains(normalizedDomainToken, StringComparison.OrdinalIgnoreCase)))
            .Select(static r => new GiExportedRule(
                r.Rule.RuleId,
                r.Rule.CSharpExpressionSource,
                SupportCount: (int)Math.Max(1, Math.Round(r.Rule.Score)),
                r.Rule.ContextBindings is null
                    ? []
                    : [.. r.Rule.ContextBindings.Select(static kv => new GiExportedRuleBinding(kv.Key, kv.Value))],
                r.Rule.VerificationScore,
                r.Rule.HierarchyLevel,
                r.KnotAnchors))
            .ToArray();

        return new GiExportedExpertisePack(
            SourceTag: string.IsNullOrWhiteSpace(domainPrefix) ? "general-expertise" : domainPrefix.Trim(),
            ExportedAtUnixMs: clock.GetUtcNow().ToUnixTimeMilliseconds(),
            Zettels: zettels,
            Rules: rules);
    }

    private static List<string> CollectSkeletonFiles(string root, HashSet<string> stacks, int maxCandidates)
    {
        var highPriority = new List<(string Path, int Priority)>();
        var stackDirs = new Stack<(string Dir, int Depth)>();
        stackDirs.Push((root, 0));

        while (stackDirs.Count > 0 && highPriority.Count < maxCandidates * 4)
        {
            var (dir, depth) = stackDirs.Pop();
            if (!Directory.Exists(dir))
            {
                continue;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files = [];
            }

            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                var ext = Path.GetExtension(name).ToLowerInvariant();
                DetectStack(name, ext, stacks);
                var prio = ScoreSkeletonPriority(name, ext, depth, f);
                if (prio > 0)
                {
                    highPriority.Add((f, prio));
                }
            }

            if (depth >= 4)
            {
                continue;
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                subDirs = [];
            }

            foreach (var sub in subDirs)
            {
                var subName = Path.GetFileName(sub);
                if (!subName.StartsWith('.') && !SkippedDirs.Contains(subName))
                {
                    stackDirs.Push((sub, depth + 1));
                }
            }
        }

        return [.. highPriority
            .OrderByDescending(static x => x.Priority)
            .ThenBy(static x => x.Path.Length)
            .Take(maxCandidates)
            .Select(static x => x.Path)];
    }

    private static void DetectStack(string name, string ext, HashSet<string> stacks)
    {
        switch (ext)
        {
            case ".cs" or ".csproj" or ".slnx" or ".sln":
                stacks.Add("C#/.NET");
                break;
            case ".dart":
                stacks.Add("Flutter/Dart");
                break;
            case ".ts" or ".tsx":
                stacks.Add("TypeScript");
                break;
            case ".rs":
                stacks.Add("Rust");
                break;
            case ".py":
                stacks.Add("Python");
                break;
            case ".go":
                stacks.Add("Go");
                break;
        }

        if (name.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Flutter/Dart"); }
        else if (name.Equals("package.json", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Node/JS"); }
        else if (name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Rust"); }
        else if (name.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase)) { stacks.Add("Python"); }
    }

    private static int ScoreSkeletonPriority(string name, string ext, int depth, string fullPath)
    {
        if (name.StartsWith('.')) { return 0; }
        if (name.Equals("CLAUDE.md", StringComparison.OrdinalIgnoreCase)
            || name.Equals("README.md", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ARCHITECTURE.md", StringComparison.OrdinalIgnoreCase))
        {
            return 100 - (depth * 5);
        }

        if (ext is ".slnx" or ".sln"
            || name.Equals("package.json", StringComparison.OrdinalIgnoreCase)
            || name.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase)
            || name.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase))
        {
            return 92 - (depth * 4);
        }

        if (ext == ".csproj")
        {
            return 78 - (depth * 3);
        }

        if (ext == ".cs")
        {
            if (fullPath.Contains("Contracts", StringComparison.OrdinalIgnoreCase)) { return 88 - (depth * 2); }
            if (name.StartsWith('I') && name.Length > 2 && char.IsUpper(name[1])) { return 84 - (depth * 2); }
            if (name.EndsWith("Module.cs", StringComparison.Ordinal) || name.Equals("Program.cs", StringComparison.Ordinal) || name.Equals("AppHost.cs", StringComparison.Ordinal)) { return 82 - (depth * 2); }
            if (name.EndsWith("Aggregate.cs", StringComparison.Ordinal) || name.EndsWith("Neuron.cs", StringComparison.Ordinal)) { return 72 - (depth * 2); }
        }

        if (ext is ".ts" or ".tsx" or ".dart" or ".rs" or ".py" or ".go")
        {
            if (name is "main.dart" or "lib.rs" or "main.rs" or "index.ts" or "app.ts" or "__init__.py" or "main.go") { return 80 - (depth * 2); }
            return 55 - (depth * 3);
        }

        if (ext == ".md" && depth <= 2)
        {
            return 65 - (depth * 4);
        }

        return 0;
    }

    private static string? TryReadGitHeadBranch(string root)
    {
        string? branch = null;
        try
        {
            var headFile = Path.Combine(root, ".git", "HEAD");
            if (File.Exists(headFile))
            {
                var line = File.ReadAllText(headFile).Trim();
                const string prefix = "ref: refs/heads/";
                branch = line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..] : line[..Math.Min(12, line.Length)];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            branch = null;
        }

        return branch;
    }

    private static string SanitizeSlug(string raw)
    {
        var chars = raw.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(clean) ? "repo" : clean;
    }

    private static bool ContainsPrivatePathOrConversationLeak(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        return text.Contains("C:\\Users\\", StringComparison.OrdinalIgnoreCase)
            || text.Contains("/Users/", StringComparison.OrdinalIgnoreCase)
            || text.Contains("User: ", StringComparison.Ordinal)
            || text.Contains("Reply: ", StringComparison.Ordinal);
    }

    private static bool ContainsAbsoluteMachinePath(string token)
        => token.Contains(":\\", StringComparison.Ordinal)
            || token.Contains(":/", StringComparison.Ordinal)
            || token.StartsWith("/Users/", StringComparison.OrdinalIgnoreCase)
            || token.StartsWith("/home/", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeSummary(string summary)
        => summary.Trim();

    private static string SanitizeAnchor(string anchor)
    {
        if (string.IsNullOrWhiteSpace(anchor)
            || anchor.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
            || ContainsAbsoluteMachinePath(anchor))
        {
            return "experience/shared";
        }

        return anchor;
    }
}

