using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal static partial class CodebaseAtlasBuilder
{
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
        string repositoryRoot, string? solutionPath, string? focusPath, CodebaseTaskItem[] tasks,
        GiTurnReceipt[] receipts, ICodeGraph? codeGraph, CancellationToken ct, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(repositoryRoot) || !Directory.Exists(repositoryRoot)) { return new CodebaseAtlasSnapshot(); }
        var allFiles = WorkspaceSourceWalker.ScanRepository(repositoryRoot, logger, ct);
        var (tier0Agg, tier1Agg, testByStem, totalFiles, totalLines, testFiles, testLines) = AggregateFiles(allFiles);
        var activeTasks = (tasks ?? []).Where(static t => t.IsActive).ToArray();
        var negativeReceipts = (receipts ?? []).Where(static r => string.Equals(r.OutcomeStatus, "Negative", StringComparison.OrdinalIgnoreCase)).ToArray();

        var nodes = new List<CodebaseAtlasNode>(tier0Agg.Count + tier1Agg.Count + 48);
        var edges = new List<CodebaseAtlasEdge>(tier1Agg.Count + 80);
        BuildTierNodes(tier0Agg, tier1Agg, activeTasks, negativeReceipts, totalLines, nodes, edges);
        await BuildHotspotNodesAsync(allFiles, focusPath, testByStem, activeTasks, negativeReceipts, repositoryRoot, codeGraph, logger, nodes, edges, ct).ConfigureAwait(true);
        AddArchitecturalEdges(tier0Agg.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), edges);
        return new CodebaseAtlasSnapshot(repositoryRoot, solutionPath, totalFiles, totalLines, testFiles, testLines, [.. nodes], [.. edges], activeTasks, receipts ?? []);
    }

    private static (Dictionary<string, NodeAcc> T0, Dictionary<string, NodeAcc> T1, Dictionary<string, List<string>> Tests,
        int TotalFiles, int TotalLines, int TestFiles, int TestLines) AggregateFiles(List<WorkspaceSourceWalker.ScannedFile> allFiles)
    {
        var t0Agg = new Dictionary<string, NodeAcc>(StringComparer.OrdinalIgnoreCase);
        var t1Agg = new Dictionary<string, NodeAcc>(StringComparer.OrdinalIgnoreCase);
        var testByStem = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        int totalFiles = 0, totalLines = 0, testFiles = 0, testLines = 0;

        foreach (var f in allFiles)
        {
            totalFiles++;
            totalLines += f.LineCount;
            if (f.IsTest) { testFiles++; testLines += f.LineCount; RegisterTestStem(testByStem, f.RelativePath); }
            Accumulate(t0Agg, f.Tier0Id, f.Tier0Label, f.Tier0Kind, 0, string.Empty, f.Tier0Path, f.LineCount);
            if (!string.IsNullOrWhiteSpace(f.Tier1Id)) { Accumulate(t1Agg, f.Tier1Id, f.Tier1Label, f.Tier1Kind, 1, f.Tier0Id, f.Tier1Path, f.LineCount); }
        }
        return (t0Agg, t1Agg, testByStem, totalFiles, totalLines, testFiles, testLines);
    }

    private static void RegisterTestStem(Dictionary<string, List<string>> testByStem, string relPath)
    {
        var stem = StripTestSuffix(Path.GetFileNameWithoutExtension(relPath));
        if (stem.Length < 3) { return; }
        if (!testByStem.TryGetValue(stem, out var list)) { list = []; testByStem[stem] = list; }
        if (list.Count < 6) { list.Add(relPath); }
    }

    private static void Accumulate(Dictionary<string, NodeAcc> agg, string id, string label, string kind, int tier, string parent, string path, int lines)
    {
        if (!agg.TryGetValue(id, out var acc)) { acc = new NodeAcc(id, label, kind, tier, parent, path); agg[id] = acc; }
        acc.FileCount++;
        acc.LineCount += lines;
    }

    private static void BuildTierNodes(
        Dictionary<string, NodeAcc> tier0Agg, Dictionary<string, NodeAcc> tier1Agg,
        CodebaseTaskItem[] activeTasks, GiTurnReceipt[] negativeReceipts, int totalLines,
        List<CodebaseAtlasNode> nodes, List<CodebaseAtlasEdge> edges)
    {
        foreach (var t0 in tier0Agg.Values.OrderByDescending(static x => x.LineCount))
        {
            nodes.Add(new CodebaseAtlasNode(t0.Id, t0.Label, $"{t0.FileCount:N0} files · {FormatLines(t0.LineCount)}",
                0, t0.Kind, string.Empty, t0.RelativePath, t0.FileCount, t0.LineCount, 0,
                CountMatchingTasks(activeTasks, t0.RelativePath, t0.Label), CountMatchingReceipts(negativeReceipts, t0.RelativePath, t0.Label),
                t0.LineCount >= 40_000, [], BuildLayerZettels(t0.Id, t0.LineCount, totalLines)));
        }
        foreach (var t1 in tier1Agg.Values.OrderByDescending(static x => x.LineCount).Take(64))
        {
            nodes.Add(new CodebaseAtlasNode(t1.Id, t1.Label, $"{t1.FileCount:N0} files · {FormatLines(t1.LineCount)}",
                1, t1.Kind, t1.ParentId, t1.RelativePath, t1.FileCount, t1.LineCount, 0,
                CountMatchingTasks(activeTasks, t1.RelativePath, t1.Label), CountMatchingReceipts(negativeReceipts, t1.RelativePath, t1.Label),
                t1.LineCount >= 12_000, [], []));
            edges.Add(new CodebaseAtlasEdge($"edge:{t1.ParentId}->{t1.Id}", t1.ParentId, t1.Id, "contains", FormatLines(t1.LineCount), Math.Max(1, t1.LineCount / 1000)));
        }
    }

    private static async Task BuildHotspotNodesAsync(
        List<WorkspaceSourceWalker.ScannedFile> allFiles, string? focusPath, Dictionary<string, List<string>> testByStem,
        CodebaseTaskItem[] activeTasks, GiTurnReceipt[] negativeReceipts, string repositoryRoot, ICodeGraph? codeGraph,
        ILogger? log, List<CodebaseAtlasNode> nodes, List<CodebaseAtlasEdge> edges, CancellationToken ct)
    {
        var cleanFocus = string.IsNullOrWhiteSpace(focusPath) ? null : focusPath.Trim().Replace('\\', '/').Trim('/');
        var visibleTier1 = nodes.Where(static n => n.Tier == 1).Select(static n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hotspots = allFiles
            .Where(f => !f.RelativePath.Contains("/generated/", StringComparison.OrdinalIgnoreCase)
                && !f.RelativePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                && !f.RelativePath.EndsWith(".g.dart", StringComparison.OrdinalIgnoreCase)
                && !f.RelativePath.EndsWith(".pb.dart", StringComparison.OrdinalIgnoreCase))
            .Where(f => cleanFocus is null || f.RelativePath.StartsWith(cleanFocus, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static f => f.LineCount).Take(cleanFocus is null ? 36 : 48);

        foreach (var file in hotspots)
        {
            var stem = Path.GetFileNameWithoutExtension(file.RelativePath);
            var coupled = testByStem.TryGetValue(StripTestSuffix(stem), out var mt)
                ? mt.Where(p => !string.Equals(p, file.RelativePath, StringComparison.OrdinalIgnoreCase)).ToArray() : [];
            var callers = await QueryCallersCountAsync(repositoryRoot, stem, file, codeGraph, nodes.Count, log, ct).ConfigureAwait(true);
            var parentId = !string.IsNullOrWhiteSpace(file.Tier1Id) && visibleTier1.Contains(file.Tier1Id) ? file.Tier1Id : file.Tier0Id;
            var fileId = $"file:{file.RelativePath}";
            var fileName = Path.GetFileName(file.RelativePath);
            nodes.Add(new CodebaseAtlasNode(fileId, fileName, $"{file.LineCount:N0} LOC" + (callers > 0 ? $" · {callers} callers" : string.Empty),
                2, file.IsTest ? "test-file" : "file", parentId, file.RelativePath, 1, file.LineCount, callers,
                CountMatchingTasks(activeTasks, file.RelativePath, fileName), CountMatchingReceipts(negativeReceipts, file.RelativePath, fileName),
                file.LineCount >= 800, coupled, file.LineCount >= 1000 ? [$"Hotspot ({file.LineCount:N0} LOC): candidate for @Ino structural decomposition."] : []));
            edges.Add(new CodebaseAtlasEdge($"edge:{parentId}->{fileId}", parentId, fileId, "file", $"{file.LineCount:N0} LOC", Math.Max(1, file.LineCount / 250)));
        }
    }

    private static async Task<int> QueryCallersCountAsync(
        string repositoryRoot, string stem, WorkspaceSourceWalker.ScannedFile file, ICodeGraph? codeGraph, int nodeCount, ILogger? log, CancellationToken ct)
    {
        if (codeGraph is null || !file.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || file.IsTest || nodeCount >= 115) { return 0; }
        try { return (await codeGraph.FindCallers(repositoryRoot, stem, 25, ct).ConfigureAwait(true)).TotalCount; }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (log is not null) { LogAtlasCallersSkipped(log, ex, stem); }
            return 0;
        }
    }

    private static void AddArchitecturalEdges(HashSet<string> presentTier0, List<CodebaseAtlasEdge> edges)
    {
        (string From, string To, string Label)[] flow =
        [
            ("layer:ui", "layer:kernel", "HTTP/2 + WS + gRPC"), ("layer:kernel", "ctx:Workspace", "Shell & MCP"),
            ("layer:kernel", "ctx:AI", "Turns & Telemetry"), ("ctx:Workspace", "ctx:AI", "Agents & GI"),
            ("ctx:Workspace", "ctx:Roslyn", "ICodeGraph"), ("ctx:Workspace", "ctx:Plugins", "Connectors"),
            ("ctx:Workspace", "layer:sandbox", "UDS Sandbox"), ("ctx:AI", "ctx:Identity", "Caller & Custody"),
            ("ctx:AI", "ctx:Infrastructure", "SQLite + CSR + CAS"), ("ctx:Identity", "ctx:Infrastructure", "PinVault + Storage"),
            ("layer:features", "ctx:Workspace", "Screens & Skills"), ("layer:features", "ctx:AI", "Venn Micro-Models"),
            ("ctx:AI", "layer:framework", "Neurons & VDM"), ("ctx:Workspace", "layer:framework", "AggregateScreen"),
            ("layer:tests", "ctx:AI", "Verifies"), ("layer:tests", "ctx:Workspace", "Verifies"),
        ];
        foreach (var (from, to, label) in flow)
        {
            if (!presentTier0.Contains(from) || !presentTier0.Contains(to)) { continue; }
            var violation = from.StartsWith("ctx:", StringComparison.Ordinal) && to.StartsWith("ctx:", StringComparison.Ordinal)
                && AllowedContextEdges.TryGetValue(from["ctx:".Length..], out var allowed) && !allowed.Contains(to["ctx:".Length..]);
            edges.Add(new CodebaseAtlasEdge($"arch:{from}->{to}", from, to, "depends", label, 3, IsViolation: violation));
        }
    }

    private static string StripTestSuffix(string name)
    {
        foreach (var suffix in new[] { "Facts", "Tests", "Test", "_test", "Steps" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length + 2) { return name[..^suffix.Length]; }
        }
        return name;
    }

    private static int CountMatchingTasks(CodebaseTaskItem[] activeTasks, string path, string label)
        => activeTasks.Count(t => (!string.IsNullOrWhiteSpace(path) && (t.Title.Contains(path, StringComparison.OrdinalIgnoreCase) || t.Key.Contains(path, StringComparison.OrdinalIgnoreCase)))
            || (!string.IsNullOrWhiteSpace(label) && t.Title.Contains(label, StringComparison.OrdinalIgnoreCase)));

    private static int CountMatchingReceipts(GiTurnReceipt[] receipts, string path, string label)
        => receipts.Count(r => r.StoredEntityIds.Any(e => (!string.IsNullOrWhiteSpace(path) && e.Contains(path, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(label) && e.Contains(label, StringComparison.OrdinalIgnoreCase))));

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

    private static string FormatLines(int lines) => lines >= 1000 ? $"{lines / 1000.0:F1}k LOC" : $"{lines} LOC";

    [LoggerMessage(Level = LogLevel.Debug, Message = "CodebaseAtlasBuilder caller lookup skipped for '{Symbol}'.")]
    private static partial void LogAtlasCallersSkipped(ILogger logger, Exception exception, string symbol);

    private sealed class NodeAcc(string id, string label, string kind, int tier, string parentId, string relativePath)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public string Kind { get; } = kind;
        public int Tier { get; } = tier;
        public string ParentId { get; } = parentId;
        public string RelativePath { get; } = relativePath;
        public int FileCount { get; set; }
        public int LineCount { get; set; }
    }
}
