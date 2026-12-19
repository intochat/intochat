using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal static partial class SymbolQueryService
{
    public static Task<SolutionMap> MapAsync(Solution solution, string solutionPath, MapQuery query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var projects = new List<ProjectNode>();
        var edges = new List<ProjectEdge>();
        var byId = solution.Projects.ToDictionary(static p => p.Id, static p => p.Name);
        foreach (var project in solution.Projects.OrderBy(static p => p.Name, StringComparer.Ordinal))
        {
            var docs = query.IncludeDocumentCounts ? project.Documents.Count() : 0;
            projects.Add(new ProjectNode(project.Name, project.FilePath ?? string.Empty, ResolveCluster(project.FilePath), docs));
            foreach (var pref in project.ProjectReferences)
            {
                if (byId.TryGetValue(pref.ProjectId, out var target))
                {
                    edges.Add(new ProjectEdge(project.Name, target));
                }
            }
        }

        return Task.FromResult(new SolutionMap(solutionPath, [.. projects], [.. edges]));
    }

    public static async Task<Skeleton> SkeletonAsync(Solution solution, SkeletonQuery query, CancellationToken ct)
    {
        var doc = FindDocumentOrThrow(solution, query.Path);
        var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        var semantic = await doc.GetSemanticModelAsync(ct).ConfigureAwait(false);
        var members = new List<SkeletonMember>();
        if (root is not null)
        {
            CollectSkeletonMembers(root, semantic, 0, members, ct);
        }

        return new Skeleton(doc.FilePath ?? query.Path, doc.Project.Name, members);
    }

    public static async Task<MemberSource> MemberAsync(Solution solution, MemberQuery query, CancellationToken ct)
    {
        var symbol = await ResolveSymbolOrThrowAsync(solution, query.SymbolId, ct).ConfigureAwait(false);
        var syntaxRef = symbol.DeclaringSyntaxReferences.FirstOrDefault()
            ?? throw new InvalidOperationException($"Symbol '{query.SymbolId}' has no syntax declaration.");
        var node = await syntaxRef.GetSyntaxAsync(ct).ConfigureAwait(false);
        var span = node.GetLocation().GetLineSpan();
        return new MemberSource(
            query.SymbolId,
            span.Path,
            span.StartLinePosition.Line + 1,
            span.EndLinePosition.Line + 1,
            node.ToFullString().Trim());
    }

    private static string ResolveCluster(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return "default";
        }

        var dir = Path.GetDirectoryName(filePath);
        return string.IsNullOrEmpty(dir) ? "default" : Path.GetFileName(dir);
    }

    private static void CollectSkeletonMembers(SyntaxNode node, SemanticModel? semantic, int depth, List<SkeletonMember> members, CancellationToken ct)
    {
        foreach (var child in node.ChildNodes())
        {
            if (child is BaseTypeDeclarationSyntax typeDecl)
            {
                AddSkeletonNode(typeDecl, typeDecl.Identifier.Text, semantic, depth, members, ct);
                CollectSkeletonMembers(typeDecl, semantic, depth + 1, members, ct);
                continue;
            }

            if (child is MemberDeclarationSyntax memberDecl && child is not BaseNamespaceDeclarationSyntax)
            {
                var sig = memberDecl.ToString().Split(['\r', '\n', '{'], 2)[0].Trim();
                AddSkeletonNode(memberDecl, sig, semantic, depth, members, ct);
                continue;
            }

            CollectSkeletonMembers(child, semantic, depth, members, ct);
        }
    }

    private static void AddSkeletonNode(SyntaxNode node, string signature, SemanticModel? semantic, int depth, List<SkeletonMember> members, CancellationToken ct)
    {
        var sym = semantic?.GetDeclaredSymbol(node, ct);
        var id = sym is not null ? GetSymbolId(sym) : signature;
        var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        members.Add(new SkeletonMember(id, node.Kind().ToString(), signature, line, depth));
    }

    private static IReadOnlyList<Document>? SelectDiagnosticDocuments(Solution solution, DiagnosticsQuery query)
        => string.IsNullOrWhiteSpace(query.Path) ? null : [FindDocumentOrThrow(solution, query.Path)];

    private static async Task<List<DiagnosticHit>> CollectDiagnosticsAsync(Solution solution, IReadOnlyList<Document>? docs, string? projectFilter, CancellationToken ct)
    {
        var hits = new List<DiagnosticHit>();
        var projects = docs is not null
            ? docs.Select(static d => d.Project).Distinct()
            : solution.Projects.Where(p => projectFilter is null || string.Equals(p.Name, projectFilter, StringComparison.OrdinalIgnoreCase));
        var pathFilter = docs?.Select(static d => d.FilePath).Where(static p => p is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var project in projects.Where(static p => p.SupportsCompilation))
        {
            var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
            if (compilation is null)
            {
                continue;
            }

            foreach (var diag in compilation.GetDiagnostics(ct).Where(static d => d.Severity >= DiagnosticSeverity.Warning))
            {
                var span = diag.Location.GetLineSpan();
                if (pathFilter is not null && !pathFilter.Contains(span.Path))
                {
                    continue;
                }

                hits.Add(new DiagnosticHit(diag.Id, diag.Severity.ToString(), diag.GetMessage(), span.Path, span.StartLinePosition.Line + 1));
            }
        }

        return hits;
    }
}
