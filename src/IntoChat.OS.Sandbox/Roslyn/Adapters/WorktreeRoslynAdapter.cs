using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class WorktreeRoslynAdapter(MSBuildSolutionLoader loader) : IWorktreeRoslyn
{
    public Task<IReadOnlyList<WorktreeSymbolInfo>> InspectSymbolsAsync(
        string worktreeRoot,
        string? relativeFilter = null,
        CancellationToken ct = default)
    {
        var root = Path.GetFullPath(worktreeRoot);
        var index = new RepositoryIndex();
        var snapshot = index.Refresh(root, ct);
        var symbols = BuildSymbolInfos(snapshot.Symbols, relativeFilter);
        return Task.FromResult<IReadOnlyList<WorktreeSymbolInfo>>(symbols);
    }

    public async Task<IReadOnlyList<WorktreeDiagnostic>> AnalyzeAsync(
        string worktreeRoot,
        IReadOnlyList<string>? relativePaths = null,
        CancellationToken ct = default)
    {
        var root = Path.GetFullPath(worktreeRoot);
        using var loaded = await loader.OpenAsync(root, new Progress<string>(), ct).ConfigureAwait(false);
        var diag = await SymbolQueryService.DiagnosticsAsync(loaded.Workspace.CurrentSolution, new DiagnosticsQuery(Limit: 500), ct)
            .ConfigureAwait(false);
        var filter = relativePaths?.Select(static p => p.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<WorktreeDiagnostic>();
        foreach (var d in diag.Items)
        {
            var rel = Path.GetRelativePath(root, d.Path).Replace('\\', '/');
            if (filter is null || filter.Contains(rel))
            {
                list.Add(new WorktreeDiagnostic(d.Id, d.Severity, d.Message, rel, d.Line));
            }
        }

        return list;
    }

    public async Task<WorktreeEditSummary> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<WorktreeCSharpEdit> edits,
        CancellationToken ct = default)
    {
        var root = Path.GetFullPath(worktreeRoot);
        var touched = new List<string>();
        var diff = new StringBuilder();
        try
        {
            foreach (var edit in edits)
            {
                await ApplyEditAsync(root, edit, touched, diff, ct).ConfigureAwait(false);
            }

            var diagnostics = await AnalyzeAsync(root, touched, ct).ConfigureAwait(false);
            var hasErrors = diagnostics.Any(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
            return new WorktreeEditSummary(!hasErrors, [.. touched.Distinct(StringComparer.OrdinalIgnoreCase)], [.. diagnostics], diff.ToString());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new WorktreeEditSummary(false, [.. touched.Distinct(StringComparer.OrdinalIgnoreCase)], [], diff.ToString(), ex.Message);
        }
    }

    private static List<WorktreeSymbolInfo> BuildSymbolInfos(IReadOnlyList<CodeSymbolNode> nodes, string? relativeFilter)
    {
        var byType = GroupMembersByType(nodes, relativeFilter);
        return
        [
            .. nodes
                .Where(n => IsTypeKind(n.Kind) && MatchesFilter(n.RelativePath, relativeFilter))
                .Select(n => new WorktreeSymbolInfo(
                    n.Name,
                    n.Container,
                    n.Kind,
                    n.RelativePath,
                    n.Line,
                    byType.TryGetValue($"{n.RelativePath}|{n.Name}", out var m) ? [.. m] : [])),
        ];
    }

    private static Dictionary<string, List<string>> GroupMembersByType(IReadOnlyList<CodeSymbolNode> nodes, string? relativeFilter)
    {
        var byType = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var node in nodes.Where(n => !IsTypeKind(n.Kind) && MatchesFilter(n.RelativePath, relativeFilter)))
        {
            var key = $"{node.RelativePath}|{node.Container.Split('.').LastOrDefault()}";
            if (!byType.TryGetValue(key, out var list))
            {
                list = [];
                byType[key] = list;
            }

            list.Add(node.Name);
        }

        return byType;
    }

    private static bool IsTypeKind(string kind)
        => kind is "class" or "interface" or "record" or "struct" or "enum" or "record struct";

    private static bool MatchesFilter(string relPath, string? filter)
        => string.IsNullOrWhiteSpace(filter) || relPath.Contains(filter.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static async Task ApplyEditAsync(
        string root,
        WorktreeCSharpEdit edit,
        List<string> touched,
        StringBuilder diff,
        CancellationToken ct)
    {
        var full = ResolveSafe(root, edit.RelativePath);
        var rel = edit.RelativePath.Replace('\\', '/');
        var exists = File.Exists(full);
        var before = exists ? await File.ReadAllTextAsync(full, ct).ConfigureAwait(false) : string.Empty;
        var after = ComputeSource(edit, rel, before, exists);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, after, ct).ConfigureAwait(false);
        touched.Add(rel);
        diff.AppendLine($"--- a/{rel}").AppendLine($"+++ b/{rel}");
    }

    private static string ComputeSource(WorktreeCSharpEdit edit, string rel, string before, bool exists)
    {
        var parse = CSharpParseOptions.Default;
        return edit.Kind switch
        {
            WorktreeCSharpEditKind.CreateTypeFile => CSharpAstEditor.CreateTypeFile(parse, edit.NamespaceName, edit.TypeKind, edit.TypeName, edit.BaseTypes, edit.Source, null),
            WorktreeCSharpEditKind.AddUsing => CSharpAstEditor.AddUsing(parse, rel, before, exists, edit.NamespaceName),
            WorktreeCSharpEditKind.AddOrReplaceMember => CSharpAstEditor.AddOrReplaceMember(parse, rel, before, exists, edit.TypeName, edit.MemberName, edit.Source),
            WorktreeCSharpEditKind.RemoveMember => CSharpAstEditor.RemoveMember(parse, rel, before, exists, edit.TypeName, edit.MemberName),
            _ => throw new ArgumentOutOfRangeException(nameof(edit), edit.Kind, "Unsupported worktree edit kind."),
        };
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
}
