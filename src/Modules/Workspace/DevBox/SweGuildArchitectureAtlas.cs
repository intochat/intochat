using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record SweArchitectLlmDraft(
    string? EpicSlug,
    string? RootComplexityDiagnosis,
    string? ChosenDddOptionSummary,
    string[]? FrameworkIdiomsVerified,
    string[]? InvariantsAndLaws,
    string? MermaidDiagram,
    SweArchitectSliceLlmDraft[]? Slices);

internal sealed record SweArchitectSliceLlmDraft(
    string? SliceId,
    string? Title,
    string? Summary,
    string[]? OwnedPaths,
    string[]? DependsOnSliceIds,
    bool TouchesUiOrDesign,
    string? TargetTestFilter,
    string[]? AcceptanceCriteria);

internal sealed record SweDeveloperEditItem(
    string? Path,
    string? Mode,
    string? TargetText,
    string? ReplacementText,
    string? FullContent);

internal sealed record SweDeveloperTurnDraft(
    string? Summary,
    SweDeveloperEditItem[]? Edits,
    string? LearnedLessonTitle,
    string[]? LearnedTriggerConcepts,
    string[]? LearnedStandingConstraints);

internal sealed record SweReviewerVerdictDraft(
    string? Verdict,
    int QualityScore,
    string? CritiqueSummary,
    string[]? ActionableFixes);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SweArchitectLlmDraft))]
[JsonSerializable(typeof(SweDeveloperTurnDraft))]
[JsonSerializable(typeof(SweReviewerVerdictDraft))]
internal sealed partial class SweGuildInternalJsonContext : JsonSerializerContext;

/// <summary>
/// Process-wide bounded gate ensuring that while up to 20 parallel <see cref="ISweWorkerLane"/> DeepSeek agents
/// reason, edit files, and inspect ASTs concurrently across 20 git worktrees, heavy <c>dotnet build</c>/<c>dotnet test</c>
/// processes execute with bounded concurrency (default 2) and <c>-p:UseSharedCompilation=false</c> without thrashing Windows I/O.
/// </summary>
internal sealed class SweGuildBuildSemaphore : IDisposable
{
    private readonly SemaphoreSlim _gate = new(2, 2);

    public async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    public void Dispose() => _gate.Dispose();

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}

/// <summary>
/// Living Architecture Atlas &amp; path-fence verifier for <c>IntoChat OS</c>.
/// Keeps <c>RelateDB</c> (<c>Graph A</c>) and <c>Graph B</c> (<see cref="IResonanceField"/>) synchronized with
/// IntoChat's 5 bounded contexts, 211 architecture ratchets, framework idioms, and live LOC complexity hotspots.
/// </summary>
internal static class SweGuildArchitectureAtlas
{
    private static readonly HashSet<string> IgnoredFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".worktrees", "artifacts", "bin", "obj", "node_modules", ".dart_tool", "build",
    };

    public static readonly string[] CanonicalArchitecturalLaws =
    [
        "Five Bounded Contexts Law (BoundedContextContractsFacts): Identity <- AI <- Plugins <- Workspace, plus Roslyn/Mesh/ComputeFabric; a context references ONLY contexts below it.",
        "Orleans & Persisted State Law (PersistedStateRules + ContractManifestFacts): every [GenerateSerializer] record/state uses [Id(n)] attributes and concrete arrays T[] (NEVER List<T>, Dictionary<K,V>, or IReadOnlyList<T> on persisted state/contracts). Any new/changed contract or [Neuron] updates ContractManifest.json when required.",
        "NativeAOT & Zero-Warning Law: TreatWarningsAsErrors=true and IsAotCompatible=true; never use unannotated reflection JSON — always bind a source-generated JsonSerializerContext.",
        "Orleans Single-Threaded Grain Turn Law: encapsulate mutable per-entity/per-brain domain state inside DDD Aggregates hosted by [Neuron] grains rather than manual lock(...) god-classes.",
        "Microsoft.Extensions.AI & Agent Framework Idioms: resolve models via IModelRoleClients / ModelCatalog (never hardcode HttpClient LLM calls), and plug turn context via AIContextProvider.",
        "IntoChat.OS.UI.Kit & FigCraft Law: use PrimaryButton/SoftButton/DangerButton, InlineSaveField, StatusChip (icons + words, never color-only dots), and .Tabular() Inter typography (never monospace).",
    ];

    public static bool PathsOverlap(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        foreach (var rawX in a)
        {
            var x = NormalizeFencePath(rawX);
            if (x.Length == 0) { continue; }
            foreach (var rawY in b)
            {
                var y = NormalizeFencePath(rawY);
                if (y.Length == 0) { continue; }
                if (x == "*" || y == "*"
                    || string.Equals(x, y, StringComparison.OrdinalIgnoreCase)
                    || x.StartsWith(y + "/", StringComparison.OrdinalIgnoreCase)
                    || y.StartsWith(x + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsPathInsideFence(string candidateRelativePath, IReadOnlyList<string> ownedPaths)
    {
        var clean = NormalizeFencePath(candidateRelativePath);
        if (clean.Length == 0)
        {
            return false;
        }

        foreach (var rawFence in ownedPaths)
        {
            var fence = NormalizeFencePath(rawFence);
            if (fence.Length == 0) { continue; }
            if (fence == "*"
                || string.Equals(clean, fence, StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith(fence + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string NormalizeFencePath(string? path)
        => string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : path.Trim().Replace('\\', '/').Trim('/');

    public static (string ModuleName, string RelativePath, int LineCount, long ByteLength)[] ScanComplexityHotspots(
        string repoRoot,
        string? targetArea,
        int maxResults = 25)
    {
        var searchRoot = string.IsNullOrWhiteSpace(targetArea)
            ? repoRoot
            : Path.GetFullPath(Path.Combine(repoRoot, NormalizeFencePath(targetArea)));

        if (File.Exists(searchRoot))
        {
            var rel = Path.GetRelativePath(repoRoot, searchRoot).Replace('\\', '/');
            var lines = CountLinesSafe(searchRoot);
            return [(InferModuleName(rel), rel, lines, new FileInfo(searchRoot).Length)];
        }

        if (!Directory.Exists(searchRoot))
        {
            return [];
        }

        var hits = new List<(string ModuleName, string RelativePath, int LineCount, long ByteLength)>();
        var stack = new Stack<string>();
        stack.Push(searchRoot);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            var dirName = Path.GetFileName(dir);
            if (IgnoredFolders.Contains(dirName))
            {
                continue;
            }

            IEnumerable<string> subDirs;
            try { subDirs = Directory.EnumerateDirectories(dir); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var sub in subDirs)
            {
                stack.Push(sub);
            }

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var file in files)
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".dart", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".g.dart", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var info = new FileInfo(file);
                var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                var lines = CountLinesSafe(file);
                hits.Add((InferModuleName(rel), rel, lines, info.Length));
            }
        }

        return [.. hits
            .OrderByDescending(static h => h.LineCount)
            .ThenByDescending(static h => h.ByteLength)
            .Take(Math.Clamp(maxResults, 1, 100))];
    }

    public static async Task<SweArchitectureAtlasReport> SynchronizeAsync(
        string repoRoot,
        string? targetArea,
        IRelateGraph? relateGraph,
        IResonanceField? resonanceField,
        ILogger logger,
        CancellationToken ct)
    {
        var hotspots = ScanComplexityHotspots(repoRoot, targetArea, maxResults: 30);
        var modules = hotspots.Select(static h => h.ModuleName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var relateNodes = 0;
        var graphBPlaybooks = 0;

        if (relateGraph is not null)
        {
            try
            {
                foreach (var mod in modules)
                {
                    await relateGraph.UpsertNodeAsync(
                        "ArchModule",
                        "name",
                        mod,
                        new Dictionary<string, object?> { ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O") },
                        ct).ConfigureAwait(true);
                    relateNodes++;
                }

                foreach (var h in hotspots.Take(20))
                {
                    await relateGraph.UpsertNodeAsync(
                        "ArchHotspot",
                        "path",
                        h.RelativePath,
                        new Dictionary<string, object?>
                        {
                            ["module"] = h.ModuleName,
                            ["lines"] = h.LineCount,
                            ["bytes"] = h.ByteLength,
                        },
                        ct).ConfigureAwait(true);
                    await relateGraph.UpsertRelationshipAsync(
                        "ArchModule",
                        "name",
                        h.ModuleName,
                        "HAS_HOTSPOT",
                        "ArchHotspot",
                        "path",
                        h.RelativePath,
                        ct: ct).ConfigureAwait(true);
                    relateNodes++;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogDebug(ex, "Optional RelateDB atlas sync skipped.");
            }
        }

        if (resonanceField is not null)
        {
            var topPaths = hotspots.Take(10).Select(static h => $"{h.RelativePath} ({h.LineCount} LOC)").ToArray();
            var areaSlug = string.IsNullOrWhiteSpace(targetArea) ? "whole-repo" : SanitizeSlug(targetArea);
            _ = await resonanceField.DistillEngineeringLesson(
                playbookId: $"playbook:arch:atlas-{areaSlug}",
                title: $"IntoChat Living Architecture Atlas ({(string.IsNullOrWhiteSpace(targetArea) ? "Repository" : targetArea)})",
                triggerConcepts: ["architecture", "refactor", "ddd", "guild", "architect", .. ExtractAreaTokens(targetArea)],
                orderedToolRecipe:
                [
                    "swe_guild_plan_blueprint",
                    "ino_workbench_prepare_worktree",
                    "ino_workbench_roslyn_outline",
                    "ino_workbench_replace_in_file",
                    "ino_workbench_roslyn_diagnostics",
                ],
                targetFiles: [.. hotspots.Take(8).Select(static h => h.RelativePath)],
                standingConstraints: CanonicalArchitecturalLaws,
                episodeUtterance: $"Synchronize IntoChat architecture atlas for {targetArea ?? "repository"}",
                episodeReplySummary: $"Top complexity hotspots: {string.Join(", ", topPaths)}",
                ct: ct).ConfigureAwait(true);
            graphBPlaybooks++;
        }

        var topFormatted = hotspots.Take(12).Select(static h => $"{h.RelativePath} ({h.LineCount} LOC)").ToArray();
        return new SweArchitectureAtlasReport(
            IndexedModules: modules.Length,
            HotspotFilesCount: hotspots.Length,
            UpsertedRelateNodes: relateNodes,
            UpsertedGraphBPlaybooks: graphBPlaybooks,
            TopHotspots: topFormatted,
            Summary: $"Synced {modules.Length} module(s) and {hotspots.Length} complexity hotspot(s) into Living Architecture Atlas.");
    }

    public static string SanitizeSlug(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "refactor";
        }

        var sb = new StringBuilder(raw.Length);
        var prevDash = true;
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevDash = false;
            }
            else if (!prevDash)
            {
                sb.Append('-');
                prevDash = true;
            }
        }

        var res = sb.ToString().Trim('-');
        if (res.Length == 0) { res = "refactor"; }
        return res.Length <= 32 ? res : res[..32].TrimEnd('-');
    }

    public static string[] ExtractAreaTokens(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return [.. text
            .Split(['/', '\\', '.', '-', '_', ' ', ',', ':'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static t => t.Length >= 3)
            .Select(static t => t.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Take(10)];
    }

    private static string InferModuleName(string relPath)
    {
        var parts = relPath.Split('/');
        if (parts.Length >= 3 && string.Equals(parts[0], "src", StringComparison.OrdinalIgnoreCase) && string.Equals(parts[1], "Modules", StringComparison.OrdinalIgnoreCase))
        {
            return parts.Length >= 4 && parts[2] is "AI" or "Workspace" or "Plugins" or "Identity" or "Infrastructure"
                ? $"{parts[2]}.{parts[3]}"
                : parts[2];
        }

        return parts.Length >= 2 ? $"{parts[0]}/{parts[1]}" : parts[0];
    }

    private static int CountLinesSafe(string fullPath)
    {
        try
        {
            var count = 0;
            using var stream = File.OpenRead(fullPath);
            var buffer = new byte[16_384];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        count++;
                    }
                }
            }

            return count + 1;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}
