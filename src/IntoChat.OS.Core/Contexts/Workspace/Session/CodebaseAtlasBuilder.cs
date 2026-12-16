using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.Session;

/// <summary>
/// Builds a live 3-tier <see cref="CodebaseAtlasSnapshot"/> for an open repository:
/// <list type="bullet">
///   <item><b>Tier 0</b>: Architectural Layers &amp; Bounded Contexts (<c>Contexts/AI</c>, <c>Contexts/Workspace</c>, <c>Contexts/Identity</c>, <c>Features/*</c>, <c>Framework</c>, <c>Flutter UI</c>, <c>Kernel/AppHost</c>, <c>Sandbox</c>, <c>Tests</c>).</item>
///   <item><b>Tier 1</b>: Modules, Slices, and Subsystems inside each Tier-0 layer.</item>
///   <item><b>Tier 2</b>: Top Hotspot Source Files (ranked by LOC &amp; complexity) + live caller counts via <see cref="ICodeGraph"/> + coupled test files.</item>
/// </list>
/// Enriches nodes with active <see cref="CodebaseTaskItem"/> tasks and negative <see cref="GiTurnReceipt"/> / Graph B Zettels.
/// </summary>
internal static partial class CodebaseAtlasBuilder
{
    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", "bin", "obj", "build", ".dart_tool", "node_modules", ".archify", "artifacts", "TestResults", "packages",
    };

    private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".dart", ".ts", ".tsx", ".js", ".py", ".rs", ".go",
    };

    // Allowed ContextBoundaryAnalyzer DB0053 DAG edges inside IntoChat.OS.Core/Contexts
    private static readonly Dictionary<string, HashSet<string>> AllowedContextEdges = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Infrastructure"] = new(StringComparer.OrdinalIgnoreCase),
        ["Identity"] = new(StringComparer.OrdinalIgnoreCase) { "Infrastructure" },
        ["Roslyn"] = new(StringComparer.OrdinalIgnoreCase) { "Infrastructure", "Identity", "Mesh", "ComputeFabric" },
        ["AI"] = new(StringComparer.OrdinalIgnoreCase) { "Infrastructure", "Identity", "Roslyn", "Mesh", "ComputeFabric" },
        ["Plugins"] = new(StringComparer.OrdinalIgnoreCase) { "Infrastructure", "Identity", "Roslyn", "Mesh", "ComputeFabric", "AI" },
        ["Release"] = new(StringComparer.OrdinalIgnoreCase) { "Infrastructure", "Identity" },
        ["Workspace"] = new(StringComparer.OrdinalIgnoreCase) { "Infrastructure", "Identity", "Roslyn", "Mesh", "ComputeFabric", "AI", "Plugins" },
    };

    public static async Task<CodebaseAtlasSnapshot> BuildAsync(
        string repositoryRoot,
        string? solutionPath,
        string? focusPath,
        CodebaseTaskItem[] tasks,
        GiTurnReceipt[] receipts,
        ICodeGraph? codeGraph,
        CancellationToken ct,
        ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        if (string.IsNullOrWhiteSpace(repositoryRoot) || !Directory.Exists(repositoryRoot))
        {
            return new CodebaseAtlasSnapshot();
        }

        var tier0Agg = new Dictionary<string, NodeAcc>(StringComparer.OrdinalIgnoreCase);
        var tier1Agg = new Dictionary<string, NodeAcc>(StringComparer.OrdinalIgnoreCase);
        var allFiles = new List<ScannedFile>(2048);
        var testByStem = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        var totalFiles = 0;
        var totalLines = 0;
        var testFiles = 0;
        var testLines = 0;

        ScanDirectory(repositoryRoot, repositoryRoot, depth: 0, allFiles, log, ct);

        foreach (var file in allFiles)
        {
            totalFiles++;
            totalLines += file.LineCount;
            if (file.IsTest)
            {
                testFiles++;
                testLines += file.LineCount;
                var stem = StripTestSuffix(Path.GetFileNameWithoutExtension(file.RelativePath));
                if (stem.Length >= 3)
                {
                    if (!testByStem.TryGetValue(stem, out var list))
                    {
                        list = [];
                        testByStem[stem] = list;
                    }
                    if (list.Count < 6)
                    {
                        list.Add(file.RelativePath);
                    }
                }
            }

            if (!tier0Agg.TryGetValue(file.Tier0Id, out var t0))
            {
                t0 = new NodeAcc(file.Tier0Id, file.Tier0Label, file.Tier0Kind, Tier: 0, ParentId: string.Empty, file.Tier0Path);
                tier0Agg[file.Tier0Id] = t0;
            }
            t0.FileCount++;
            t0.LineCount += file.LineCount;

            if (!string.IsNullOrWhiteSpace(file.Tier1Id))
            {
                if (!tier1Agg.TryGetValue(file.Tier1Id, out var t1))
                {
                    t1 = new NodeAcc(file.Tier1Id, file.Tier1Label, file.Tier1Kind, Tier: 1, ParentId: file.Tier0Id, file.Tier1Path);
                    tier1Agg[file.Tier1Id] = t1;
                }
                t1.FileCount++;
                t1.LineCount += file.LineCount;
            }
        }

        // Overlay active tasks & negative GI receipts onto matching paths/modules
        var activeTasks = (tasks ?? []).Where(static t => t.IsActive).ToArray();
        var negativeReceipts = (receipts ?? []).Where(static r => string.Equals(r.OutcomeStatus, "Negative", StringComparison.OrdinalIgnoreCase)).ToArray();

        // Select top hotspot Tier-2 files (either inside focusPath or top 36 largest non-generated files across the repo)
        var cleanFocus = string.IsNullOrWhiteSpace(focusPath) ? null : focusPath.Trim().Replace('\\', '/').Trim('/');
        var candidateHotspots = allFiles
            .Where(f => !f.RelativePath.Contains("/generated/", StringComparison.OrdinalIgnoreCase)
                && !f.RelativePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                && !f.RelativePath.EndsWith(".g.dart", StringComparison.OrdinalIgnoreCase)
                && !f.RelativePath.EndsWith(".pb.dart", StringComparison.OrdinalIgnoreCase))
            .Where(f => cleanFocus is null || f.RelativePath.StartsWith(cleanFocus, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static f => f.LineCount)
            .Take(cleanFocus is null ? 36 : 48)
            .ToArray();

        var nodes = new List<CodebaseAtlasNode>(tier0Agg.Count + tier1Agg.Count + candidateHotspots.Length);
        var edges = new List<CodebaseAtlasEdge>(tier1Agg.Count + candidateHotspots.Length + 32);

        foreach (var t0 in tier0Agg.Values.OrderByDescending(static x => x.LineCount))
        {
            var taskHits = CountMatchingTasks(activeTasks, t0.RelativePath, t0.Label);
            var inhibitions = CountMatchingReceipts(negativeReceipts, t0.RelativePath, t0.Label);
            nodes.Add(new CodebaseAtlasNode(
                Id: t0.Id,
                Label: t0.Label,
                Subtitle: $"{t0.FileCount:N0} files · {FormatLines(t0.LineCount)}",
                Tier: 0,
                Kind: t0.Kind,
                ParentId: string.Empty,
                RelativePath: t0.RelativePath,
                FileCount: t0.FileCount,
                LineCount: t0.LineCount,
                CallerCount: 0,
                ActiveTaskCount: taskHits,
                InhibitionCount: inhibitions,
                IsHotspot: t0.LineCount >= 40_000,
                RelatedTests: [],
                ZettelSummaries: BuildLayerZettels(t0.Id, t0.LineCount, totalLines)));
        }

        foreach (var t1 in tier1Agg.Values.OrderByDescending(static x => x.LineCount).Take(64))
        {
            var taskHits = CountMatchingTasks(activeTasks, t1.RelativePath, t1.Label);
            var inhibitions = CountMatchingReceipts(negativeReceipts, t1.RelativePath, t1.Label);
            nodes.Add(new CodebaseAtlasNode(
                Id: t1.Id,
                Label: t1.Label,
                Subtitle: $"{t1.FileCount:N0} files · {FormatLines(t1.LineCount)}",
                Tier: 1,
                Kind: t1.Kind,
                ParentId: t1.ParentId,
                RelativePath: t1.RelativePath,
                FileCount: t1.FileCount,
                LineCount: t1.LineCount,
                CallerCount: 0,
                ActiveTaskCount: taskHits,
                InhibitionCount: inhibitions,
                IsHotspot: t1.LineCount >= 12_000,
                RelatedTests: [],
                ZettelSummaries: []));

            edges.Add(new CodebaseAtlasEdge(
                Id: $"edge:{t1.ParentId}->{t1.Id}",
                FromId: t1.ParentId,
                ToId: t1.Id,
                Kind: "contains",
                Label: FormatLines(t1.LineCount),
                Weight: Math.Max(1, t1.LineCount / 1000)));
        }

        var visibleTier1Ids = nodes.Where(static n => n.Tier == 1).Select(static n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var file in candidateHotspots)
        {
            var stem = Path.GetFileNameWithoutExtension(file.RelativePath);
            var coupledTests = testByStem.TryGetValue(StripTestSuffix(stem), out var matchedTests)
                ? matchedTests.Where(p => !string.Equals(p, file.RelativePath, StringComparison.OrdinalIgnoreCase)).ToArray()
                : [];

            var callerCount = 0;
            if (codeGraph is not null && file.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !file.IsTest && nodes.Count < 115)
            {
                try
                {
                    var callers = await codeGraph.FindCallers(repositoryRoot, stem, limit: 25, ct).ConfigureAwait(true);
                    callerCount = callers.TotalCount;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    LogAtlasCallersSkipped(log, ex, stem);
                    callerCount = 0;
                }
            }

            var parentId = !string.IsNullOrWhiteSpace(file.Tier1Id) && visibleTier1Ids.Contains(file.Tier1Id)
                ? file.Tier1Id
                : file.Tier0Id;
            var fileId = $"file:{file.RelativePath}";
            var fileName = Path.GetFileName(file.RelativePath);
            var taskHits = CountMatchingTasks(activeTasks, file.RelativePath, fileName);
            var inhibitions = CountMatchingReceipts(negativeReceipts, file.RelativePath, fileName);

            nodes.Add(new CodebaseAtlasNode(
                Id: fileId,
                Label: fileName,
                Subtitle: $"{file.LineCount:N0} LOC" + (callerCount > 0 ? $" · {callerCount} callers" : string.Empty),
                Tier: 2,
                Kind: file.IsTest ? "test-file" : "file",
                ParentId: parentId,
                RelativePath: file.RelativePath,
                FileCount: 1,
                LineCount: file.LineCount,
                CallerCount: callerCount,
                ActiveTaskCount: taskHits,
                InhibitionCount: inhibitions,
                IsHotspot: file.LineCount >= 800,
                RelatedTests: coupledTests,
                ZettelSummaries: file.LineCount >= 1000
                    ? [$"Hotspot ({file.LineCount:N0} LOC): candidate for @Ino structural decomposition."]
                    : []));

            edges.Add(new CodebaseAtlasEdge(
                Id: $"edge:{parentId}->{fileId}",
                FromId: parentId,
                ToId: fileId,
                Kind: "file",
                Label: $"{file.LineCount:N0} LOC",
                Weight: Math.Max(1, file.LineCount / 250)));
        }

        // Add architectural Tier-0 bounded-context & layer dependency edges
        AddArchitecturalEdges(tier0Agg.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), edges);

        return new CodebaseAtlasSnapshot(
            Repository: repositoryRoot,
            SolutionPath: solutionPath,
            TotalFiles: totalFiles,
            TotalLines: totalLines,
            TestFiles: testFiles,
            TestLines: testLines,
            Nodes: [.. nodes],
            Edges: [.. edges],
            ActiveTasks: activeTasks,
            RecentGiReceipts: receipts ?? []);
    }

    private static void AddArchitecturalEdges(HashSet<string> presentTier0, List<CodebaseAtlasEdge> edges)
    {
        (string From, string To, string Label)[] canonicalFlow =
        [
            ("layer:ui", "layer:kernel", "HTTP/2 + WS + gRPC"),
            ("layer:kernel", "ctx:Workspace", "Shell & MCP"),
            ("layer:kernel", "ctx:AI", "Turns & Telemetry"),
            ("ctx:Workspace", "ctx:AI", "Agents & GI"),
            ("ctx:Workspace", "ctx:Roslyn", "ICodeGraph"),
            ("ctx:Workspace", "ctx:Plugins", "Connectors"),
            ("ctx:Workspace", "layer:sandbox", "UDS Sandbox"),
            ("ctx:AI", "ctx:Identity", "Caller & Custody"),
            ("ctx:AI", "ctx:Infrastructure", "SQLite + CSR + CAS"),
            ("ctx:Identity", "ctx:Infrastructure", "PinVault + Storage"),
            ("layer:features", "ctx:Workspace", "Screens & Skills"),
            ("layer:features", "ctx:AI", "Venn Micro-Models"),
            ("ctx:AI", "layer:framework", "Neurons & VDM"),
            ("ctx:Workspace", "layer:framework", "AggregateScreen"),
            ("layer:tests", "ctx:AI", "Verifies"),
            ("layer:tests", "ctx:Workspace", "Verifies"),
        ];

        foreach (var (from, to, label) in canonicalFlow)
        {
            if (presentTier0.Contains(from) && presentTier0.Contains(to))
            {
                var isViolation = from.StartsWith("ctx:", StringComparison.Ordinal)
                    && to.StartsWith("ctx:", StringComparison.Ordinal)
                    && AllowedContextEdges.TryGetValue(from["ctx:".Length..], out var allowed)
                    && !allowed.Contains(to["ctx:".Length..]);

                edges.Add(new CodebaseAtlasEdge(
                    Id: $"arch:{from}->{to}",
                    FromId: from,
                    ToId: to,
                    Kind: "depends",
                    Label: label,
                    Weight: 3,
                    IsViolation: isViolation));
            }
        }
    }

    private static void ScanDirectory(string repoRoot, string currentDir, int depth, List<ScannedFile> results, ILogger log, CancellationToken ct)
    {
        if (depth > 9 || results.Count >= 6000)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(currentDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogAtlasScanSkipped(log, ex, currentDir);
            return;
        }

        foreach (var file in files)
        {
            if (results.Count >= 6000)
            {
                break;
            }

            var ext = Path.GetExtension(file);
            if (!SourceExtensions.Contains(ext))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(file);
                if (info.Length == 0 || info.Length > 2 * 1024 * 1024)
                {
                    continue;
                }

                var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                var lines = CountLinesFast(file);
                results.Add(ClassifyFile(rel, lines));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogAtlasScanSkipped(log, ex, file);
            }
        }

        IEnumerable<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories(currentDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogAtlasScanSkipped(log, ex, currentDir);
            return;
        }

        foreach (var sub in dirs)
        {
            var name = Path.GetFileName(sub);
            if (name.StartsWith('.') || IgnoredDirs.Contains(name))
            {
                continue;
            }

            ScanDirectory(repoRoot, sub, depth + 1, results, log, ct);
        }
    }

    private static ScannedFile ClassifyFile(string rel, int lines)
    {
        var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var isTest = parts[0].Equals("tests", StringComparison.OrdinalIgnoreCase)
            || (parts.Length > 1 && parts[0].Equals("ui", StringComparison.OrdinalIgnoreCase) && parts[1].Equals("test", StringComparison.OrdinalIgnoreCase))
            || (parts.Length > 1 && parts[0].Equals("framework", StringComparison.OrdinalIgnoreCase) && parts[1].Equals("tests", StringComparison.OrdinalIgnoreCase))
            || rel.EndsWith("Facts.cs", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith("_test.dart", StringComparison.OrdinalIgnoreCase);

        // 1. Core Bounded Contexts: src/IntoChat.OS.Core/Contexts/<Context>/<Slice>/...
        if (parts.Length >= 4
            && parts[0].Equals("src", StringComparison.OrdinalIgnoreCase)
            && parts[1].Equals("IntoChat.OS.Core", StringComparison.OrdinalIgnoreCase)
            && parts[2].Equals("Contexts", StringComparison.OrdinalIgnoreCase))
        {
            var ctx = parts[3];
            var slice = parts.Length >= 5 && !parts[4].EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? parts[4] : "Root";
            return new ScannedFile(
                rel,
                lines,
                isTest,
                Tier0Id: $"ctx:{ctx}",
                Tier0Label: $"{ctx} Context",
                Tier0Kind: "context",
                Tier0Path: $"src/IntoChat.OS.Core/Contexts/{ctx}",
                Tier1Id: $"slice:{ctx}/{slice}",
                Tier1Label: $"{ctx} · {slice}",
                Tier1Kind: "slice",
                Tier1Path: slice == "Root" ? $"src/IntoChat.OS.Core/Contexts/{ctx}" : $"src/IntoChat.OS.Core/Contexts/{ctx}/{slice}");
        }

        // 2. Core Features: src/IntoChat.OS.Core/Features/<Feature>/...
        if (parts.Length >= 4
            && parts[0].Equals("src", StringComparison.OrdinalIgnoreCase)
            && parts[1].Equals("IntoChat.OS.Core", StringComparison.OrdinalIgnoreCase)
            && parts[2].Equals("Features", StringComparison.OrdinalIgnoreCase))
        {
            var feat = parts[3];
            return new ScannedFile(
                rel,
                lines,
                isTest,
                Tier0Id: "layer:features",
                Tier0Label: "Features & Skills",
                Tier0Kind: "layer",
                Tier0Path: "src/IntoChat.OS.Core/Features",
                Tier1Id: $"feat:{feat}",
                Tier1Label: feat,
                Tier1Kind: "feature",
                Tier1Path: $"src/IntoChat.OS.Core/Features/{feat}");
        }

        // 3. Sandbox
        if (parts.Length >= 2 && parts[0].Equals("src", StringComparison.OrdinalIgnoreCase) && parts[1].Contains("Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            var sub = parts.Length >= 3 && !parts[2].EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? parts[2] : "Host";
            return new ScannedFile(
                rel,
                lines,
                isTest,
                Tier0Id: "layer:sandbox",
                Tier0Label: "Roslyn & BDD Sandbox",
                Tier0Kind: "sandbox",
                Tier0Path: "src/IntoChat.OS.Sandbox",
                Tier1Id: $"sandbox:{sub}",
                Tier1Label: $"Sandbox · {sub}",
                Tier1Kind: "module",
                Tier1Path: sub == "Host" ? "src/IntoChat.OS.Sandbox" : $"src/IntoChat.OS.Sandbox/{sub}");
        }

        // 4. Kernel, AppHost & Contracts under src/
        if (parts[0].Equals("src", StringComparison.OrdinalIgnoreCase))
        {
            var proj = parts.Length >= 2 ? parts[1] : "src";
            var sub = parts.Length >= 3 && !parts[2].Contains('.', StringComparison.Ordinal) ? $"{proj}/{parts[2]}" : proj;
            return new ScannedFile(
                rel,
                lines,
                isTest,
                Tier0Id: "layer:kernel",
                Tier0Label: "Kernel, AppHost & Contracts",
                Tier0Kind: "kernel",
                Tier0Path: "src",
                Tier1Id: $"src:{sub}",
                Tier1Label: sub,
                Tier1Kind: "project",
                Tier1Path: $"src/{sub}");
        }

        // 5. Flutter UI
        if (parts[0].Equals("ui", StringComparison.OrdinalIgnoreCase))
        {
            if (isTest)
            {
                return new ScannedFile(
                    rel,
                    lines,
                    IsTest: true,
                    Tier0Id: "layer:tests",
                    Tier0Label: "Tests Suite",
                    Tier0Kind: "tests",
                    Tier0Path: "tests",
                    Tier1Id: "test:ui",
                    Tier1Label: "Flutter Widget Tests",
                    Tier1Kind: "test-suite",
                    Tier1Path: "ui/test");
            }

            var area = parts.Length >= 3 && parts[1].Equals("lib", StringComparison.OrdinalIgnoreCase) ? parts[2] : "shell";
            if (area.Equals("src", StringComparison.OrdinalIgnoreCase) && parts.Length >= 4)
            {
                area = $"src/{parts[3]}";
            }
            return new ScannedFile(
                rel,
                lines,
                IsTest: false,
                Tier0Id: "layer:ui",
                Tier0Label: "Flutter UI Shell",
                Tier0Kind: "frontend",
                Tier0Path: "ui/lib",
                Tier1Id: $"ui:{area}",
                Tier1Label: $"UI · {area}",
                Tier1Kind: "ui-slice",
                Tier1Path: $"ui/lib/{area}");
        }

        // 6. DigitalBrain Framework
        if (parts[0].Equals("framework", StringComparison.OrdinalIgnoreCase))
        {
            if (isTest)
            {
                return new ScannedFile(
                    rel,
                    lines,
                    IsTest: true,
                    Tier0Id: "layer:tests",
                    Tier0Label: "Tests Suite",
                    Tier0Kind: "tests",
                    Tier0Path: "tests",
                    Tier1Id: "test:framework",
                    Tier1Label: "Framework Tests",
                    Tier1Kind: "test-suite",
                    Tier1Path: "framework/tests");
            }

            var pkg = parts.Length >= 3 ? parts[2] : "DigitalBrain";
            return new ScannedFile(
                rel,
                lines,
                IsTest: false,
                Tier0Id: "layer:framework",
                Tier0Label: "DigitalBrain Framework",
                Tier0Kind: "framework",
                Tier0Path: "framework/src",
                Tier1Id: $"fw:{pkg}",
                Tier1Label: pkg,
                Tier1Kind: "package",
                Tier1Path: $"framework/src/{pkg}");
        }

        // 7. Tests
        if (isTest)
        {
            var suite = parts.Length >= 2 ? parts[1] : "Unit";
            return new ScannedFile(
                rel,
                lines,
                IsTest: true,
                Tier0Id: "layer:tests",
                Tier0Label: "Tests Suite",
                Tier0Kind: "tests",
                Tier0Path: "tests",
                Tier1Id: $"test:{suite}",
                Tier1Label: suite.Replace("IntoChat.OS.", string.Empty, StringComparison.Ordinal),
                Tier1Kind: "test-suite",
                Tier1Path: $"tests/{suite}");
        }

        // 8. Root / Tooling
        return new ScannedFile(
            rel,
            lines,
            isTest,
            Tier0Id: "layer:kernel",
            Tier0Label: "Kernel, AppHost & Contracts",
            Tier0Kind: "kernel",
            Tier0Path: ".",
            Tier1Id: "src:root",
            Tier1Label: "CLI & Root",
            Tier1Kind: "project",
            Tier1Path: ".");
    }

    private static int CountLinesFast(string path)
    {
        var count = 1;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 16_384);
        Span<byte> buf = stackalloc byte[8192];
        int read;
        while ((read = fs.Read(buf)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                if (buf[i] == (byte)'\n')
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static string StripTestSuffix(string name)
    {
        foreach (var suffix in new[] { "Facts", "Tests", "Test", "_test", "Steps" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length + 2)
            {
                return name[..^suffix.Length];
            }
        }
        return name;
    }

    private static int CountMatchingTasks(CodebaseTaskItem[] activeTasks, string path, string label)
    {
        if (activeTasks.Length == 0) { return 0; }
        var count = 0;
        foreach (var t in activeTasks)
        {
            if ((!string.IsNullOrWhiteSpace(path) && (t.Title.Contains(path, StringComparison.OrdinalIgnoreCase) || t.Key.Contains(path, StringComparison.OrdinalIgnoreCase)))
                || (!string.IsNullOrWhiteSpace(label) && t.Title.Contains(label, StringComparison.OrdinalIgnoreCase)))
            {
                count++;
            }
        }
        return count;
    }

    private static int CountMatchingReceipts(GiTurnReceipt[] negativeReceipts, string path, string label)
    {
        if (negativeReceipts.Length == 0) { return 0; }
        var count = 0;
        foreach (var r in negativeReceipts)
        {
            if (r.StoredEntityIds.Any(e => (!string.IsNullOrWhiteSpace(path) && e.Contains(path, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(label) && e.Contains(label, StringComparison.OrdinalIgnoreCase))))
            {
                count++;
            }
        }
        return count;
    }

    private static string[] BuildLayerZettels(string tier0Id, int layerLines, int totalLines)
    {
        var pct = totalLines > 0 ? layerLines * 100.0 / totalLines : 0.0;
        return tier0Id switch
        {
            "ctx:AI" => [$"AI Bounded Context ({pct:F1}% of repo): owns Agents, Resonance Graph B, DecisionGate VDM, Perception, Calls & Voice."],
            "ctx:Workspace" => [$"Workspace Context ({pct:F1}% of repo): owns CodebaseSession, Marketplace, SkillMastery, DevBox Compartments & Shell."],
            "layer:tests" => [$"Test Suite ({pct:F1}% of repo): target bloated TestOS.Local setups and fake regex BDD steps for simplification."],
            "layer:framework" => [$"DigitalBrain Framework ({pct:F1}% of repo): Orleans Neuron<T> runtime, VDM SIMD compiler, Graph B engine & 32 Roslyn analyzers."],
            "layer:ui" => [$"Flutter Native UI ({pct:F1}% of repo): Desktop window shell, Chat/Voice, 120Hz 3D BrainViz & Codebase Atlas."],
            _ => [$"{pct:F1}% of repository lines."],
        };
    }

    private static string FormatLines(int lines)
        => lines >= 1000 ? $"{lines / 1000.0:F1}k LOC" : $"{lines} LOC";

    [LoggerMessage(Level = LogLevel.Debug, Message = "CodebaseAtlasBuilder skipped unreadable path '{Path}'.")]
    private static partial void LogAtlasScanSkipped(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "CodebaseAtlasBuilder caller lookup skipped for '{Symbol}'.")]
    private static partial void LogAtlasCallersSkipped(ILogger logger, Exception exception, string symbol);

    private sealed class NodeAcc(string id, string label, string kind, int Tier, string ParentId, string relativePath)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public string Kind { get; } = kind;
        public int Tier { get; } = Tier;
        public string ParentId { get; } = ParentId;
        public string RelativePath { get; } = relativePath;
        public int FileCount { get; set; }
        public int LineCount { get; set; }
    }

    private sealed record ScannedFile(
        string RelativePath,
        int LineCount,
        bool IsTest,
        string Tier0Id,
        string Tier0Label,
        string Tier0Kind,
        string Tier0Path,
        string Tier1Id,
        string Tier1Label,
        string Tier1Kind,
        string Tier1Path);
}
