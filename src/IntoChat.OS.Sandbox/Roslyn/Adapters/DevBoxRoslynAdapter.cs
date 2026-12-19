using System.Collections.Concurrent;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class DevBoxRoslynAdapter(MSBuildSolutionLoader loader, ILogger<DevBoxRoslynAdapter> logger) : IDevBoxRoslynEngine, IDisposable
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, LoadedSolution> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<RoslynSolutionStateSnapshot> GetStateAsync(string worktreeRoot, CancellationToken ct = default)
    {
        var loaded = await LoadAsync(worktreeRoot, forceReload: false, ct).ConfigureAwait(false);
        var solution = loaded.Workspace.CurrentSolution;
        var projects = solution.Projects.ToArray();
        var refCount = projects.Sum(static p => p.MetadataReferences.Count);
        var diag = await SymbolQueryService.DiagnosticsAsync(solution, new DiagnosticsQuery(Limit: 500), ct).ConfigureAwait(false);
        var detail = loaded.Failures.Count > 0 ? string.Join("; ", loaded.Failures.Take(3)) : null;
        return new RoslynSolutionStateSnapshot(
            loaded.EntryPath ?? worktreeRoot,
            projects.Length > 0,
            projects.Length,
            projects.Sum(static p => p.Documents.Count()),
            refCount,
            diag.ErrorCount,
            diag.WarningCount,
            detail);
    }

    public async Task<RoslynSymbolMatch[]> SearchSymbolsAsync(string worktreeRoot, string query, int limit = 50, CancellationToken ct = default)
    {
        var loaded = await LoadAsync(worktreeRoot, forceReload: false, ct).ConfigureAwait(false);
        var res = await SymbolQueryService.FindSymbolsAsync(loaded.Workspace.CurrentSolution, new SymbolSearch(query, limit), ct).ConfigureAwait(false);
        var root = Path.GetFullPath(worktreeRoot);
        return [.. res.Items.Select(h => new RoslynSymbolMatch(h.Id, h.Kind, h.Name, h.Display, h.Project, ToRel(root, h.Path), h.Line))];
    }

    public async Task<RoslynOutlineNode[]> OutlineAsync(string worktreeRoot, string relativePath, CancellationToken ct = default)
    {
        var full = ResolveSafe(worktreeRoot, relativePath);
        var loaded = await LoadAsync(worktreeRoot, forceReload: false, ct).ConfigureAwait(false);
        var skeleton = await SymbolQueryService.SkeletonAsync(loaded.Workspace.CurrentSolution, new SkeletonQuery(full), ct).ConfigureAwait(false);
        return [.. skeleton.Members.Select(static m => new RoslynOutlineNode(m.Id, m.Kind, m.Signature, m.Line, m.Depth))];
    }

    public async Task<RoslynCallerMatch[]> CallersOfAsync(string worktreeRoot, string symbolId, int limit = 50, CancellationToken ct = default)
    {
        var loaded = await LoadAsync(worktreeRoot, forceReload: false, ct).ConfigureAwait(false);
        var res = await SymbolQueryService.CallersAsync(loaded.Workspace.CurrentSolution, new CallersQuery(symbolId, limit), ct).ConfigureAwait(false);
        var root = Path.GetFullPath(worktreeRoot);
        return [.. res.Items.Select(c => new RoslynCallerMatch(c.Id, c.Display, ToRel(root, c.Path), c.Line, c.Project))];
    }

    public async Task<RoslynDiagnosticEntry[]> DiagnosticsAsync(
        string worktreeRoot,
        string? relativePath = null,
        string? projectName = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        var loaded = await LoadAsync(worktreeRoot, forceReload: false, ct).ConfigureAwait(false);
        var pathFilter = string.IsNullOrWhiteSpace(relativePath) ? null : ResolveSafe(worktreeRoot, relativePath);
        var res = await SymbolQueryService.DiagnosticsAsync(loaded.Workspace.CurrentSolution, new DiagnosticsQuery(pathFilter, projectName, limit), ct)
            .ConfigureAwait(false);
        var root = Path.GetFullPath(worktreeRoot);
        return [.. res.Items.Select(d => new RoslynDiagnosticEntry(d.Id, d.Severity, d.Message, ToRel(root, d.Path), d.Line, 1, true))];
    }

    public async Task<RoslynWorktreeEditResult> ApplyEditsAsync(string worktreeRoot, IReadOnlyList<RoslynWorktreeEdit> edits, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(worktreeRoot);
        var touched = new List<string>();
        var diff = new StringBuilder();
        try
        {
            foreach (var edit in edits)
            {
                await ApplySingleEditAsync(root, edit, touched, diff, ct).ConfigureAwait(false);
            }

            var loaded = await LoadAsync(root, forceReload: true, ct).ConfigureAwait(false);
            var diags = await DiagnosticsAsync(root, limit: 100, ct: ct).ConfigureAwait(false);
            var hasErrors = diags.Any(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
            return new RoslynWorktreeEditResult(!hasErrors, [.. touched.Distinct(StringComparer.OrdinalIgnoreCase)], diags, diff.ToString());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "DevBox Roslyn edit failed for {Root}.", root);
            return new RoslynWorktreeEditResult(false, [.. touched.Distinct(StringComparer.OrdinalIgnoreCase)], [], diff.ToString(), ex.Message);
        }
    }

    public void Dispose()
    {
        foreach (var entry in _cache.Values)
        {
            entry.Dispose();
        }

        _cache.Clear();
        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }

        _locks.Clear();
    }

    private async Task<LoadedSolution> LoadAsync(string worktreeRoot, bool forceReload, CancellationToken ct)
    {
        var root = Path.GetFullPath(worktreeRoot);
        if (!forceReload && _cache.TryGetValue(root, out var existing))
        {
            return existing;
        }

        var gate = _locks.GetOrAdd(root, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceReload && _cache.TryGetValue(root, out existing))
            {
                return existing;
            }

            var loaded = await loader.OpenAsync(root, new Progress<string>(), ct).ConfigureAwait(false);
            return SwapCachedSolution(root, loaded);
        }
        finally
        {
            gate.Release();
        }
    }

    private LoadedSolution SwapCachedSolution(string root, LoadedSolution loaded)
    {
        if (_cache.TryGetValue(root, out var old))
        {
            old.Dispose();
        }

        _cache[root] = loaded;
        return loaded;
    }

    private static async Task ApplySingleEditAsync(
        string root,
        RoslynWorktreeEdit edit,
        List<string> touched,
        StringBuilder diff,
        CancellationToken ct)
    {
        var full = ResolveSafe(root, edit.RelativePath);
        var rel = edit.RelativePath.Replace('\\', '/');
        var exists = File.Exists(full);
        var before = exists ? await File.ReadAllTextAsync(full, ct).ConfigureAwait(false) : string.Empty;
        var after = ComputeEditedSource(edit, rel, before, exists);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, after, ct).ConfigureAwait(false);
        touched.Add(rel);
        diff.AppendLine($"--- a/{rel}").AppendLine($"+++ b/{rel}");
    }

    private static string ComputeEditedSource(RoslynWorktreeEdit edit, string rel, string before, bool exists)
    {
        var parse = CSharpParseOptions.Default;
        return edit.Kind switch
        {
            RoslynWorktreeEditKind.ReplaceFileText => edit.Source ?? string.Empty,
            RoslynWorktreeEditKind.CreateTypeFile => CSharpAstEditor.CreateTypeFile(parse, edit.NamespaceName, edit.TypeKind, edit.TypeName, edit.BaseTypes, edit.Source, null),
            RoslynWorktreeEditKind.AddUsing => CSharpAstEditor.AddUsing(parse, rel, before, exists, edit.NamespaceName),
            RoslynWorktreeEditKind.AddOrReplaceMember => CSharpAstEditor.AddOrReplaceMember(parse, rel, before, exists, edit.TypeName, edit.MemberName, edit.Source),
            RoslynWorktreeEditKind.RemoveMember => CSharpAstEditor.RemoveMember(parse, rel, before, exists, edit.TypeName, edit.MemberName),
            RoslynWorktreeEditKind.ReplaceLineRange => ReplaceLines(before, edit.StartLine ?? 1, edit.EndLine ?? 1, edit.Source ?? string.Empty),
            _ => throw new ArgumentOutOfRangeException(nameof(edit), edit.Kind, "Unsupported DevBox edit kind."),
        };
    }

    private static string ReplaceLines(string before, int startLine, int endLine, string replacement)
    {
        var lines = before.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var s = Math.Clamp(startLine - 1, 0, lines.Count);
        var count = Math.Clamp(endLine - startLine + 1, 0, lines.Count - s);
        lines.RemoveRange(s, count);
        lines.Insert(s, replacement.TrimEnd('\r', '\n'));
        return string.Join('\n', lines);
    }

    private static string ResolveSafe(string root, string relPath)
    {
        try
        {
            return PathConfinement.ResolveUnder(root, relPath, refuseLinks: true);
        }
        catch (ConfinementDenied ex)
        {
            throw new UnauthorizedAccessException(ex.Message, ex);
        }
    }

    private static string ToRel(string root, string fullPath)
        => string.IsNullOrEmpty(fullPath) ? string.Empty : Path.GetRelativePath(root, fullPath).Replace('\\', '/');
}
