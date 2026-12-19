using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal static partial class SymbolQueryService
{
    public static string GetSymbolId(ISymbol symbol)
        => DocumentationCommentId.CreateDeclarationId(symbol) ?? symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    public static async Task<ISymbol?> ResolveSymbolAsync(Solution solution, string symbolId, CancellationToken ct)
    {
        foreach (var project in solution.Projects.Where(static p => p.SupportsCompilation))
        {
            var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
            if (compilation is null)
            {
                continue;
            }

            if (DocumentationCommentId.GetFirstSymbolForDeclarationId(symbolId, compilation) is { } matched)
            {
                return matched;
            }
        }

        return await ResolveFallbackByNameAsync(solution, symbolId, ct).ConfigureAwait(false);
    }

    public static async Task<ISymbol> ResolveSymbolOrThrowAsync(Solution solution, string symbolId, CancellationToken ct)
        => await ResolveSymbolAsync(solution, symbolId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Symbol '{symbolId}' was not found in the workspace.");

    public static Document FindDocumentOrThrow(Solution solution, string path)
    {
        var normalized = path.Replace('\\', '/');
        var doc = solution.Projects.SelectMany(static p => p.Documents)
            .FirstOrDefault(d => MatchesDocumentPath(d, path, normalized));
        return doc ?? throw new FileNotFoundException($"Document '{path}' is not part of the open solution.", path);
    }

    public static bool TryToHit(ISymbol symbol, string projectName, out SymbolHit hit)
    {
        var loc = symbol.Locations.FirstOrDefault(static l => l.IsInSource);
        if (loc is null)
        {
            hit = default!;
            return false;
        }

        var span = loc.GetLineSpan();
        hit = new SymbolHit(
            GetSymbolId(symbol),
            symbol.Kind.ToString(),
            symbol.Name,
            symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            projectName,
            span.Path,
            span.StartLinePosition.Line + 1);
        return true;
    }

    private static async Task<ISymbol?> ResolveFallbackByNameAsync(Solution solution, string symbolId, CancellationToken ct)
    {
        var shortName = symbolId.Split(['.', ':'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? symbolId;
        foreach (var project in solution.Projects.Where(static p => p.SupportsCompilation))
        {
            var found = await SymbolFinder.FindDeclarationsAsync(project, shortName, ignoreCase: false, SymbolFilter.TypeAndMember, ct)
                .ConfigureAwait(false);
            var exact = found.FirstOrDefault(s => string.Equals(GetSymbolId(s), symbolId, StringComparison.Ordinal)
                || string.Equals(s.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), symbolId, StringComparison.Ordinal));
            if (exact is not null)
            {
                return exact;
            }
        }

        return null;
    }

    private static bool MatchesPathFilter(ISymbol symbol, string? pathFilter)
    {
        if (string.IsNullOrWhiteSpace(pathFilter))
        {
            return true;
        }

        var normalized = pathFilter.Replace('\\', '/');
        return symbol.Locations.Any(l => l.IsInSource && (l.SourceTree?.FilePath.Replace('\\', '/').Contains(normalized, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private static bool MatchesDocumentPath(Document doc, string raw, string normalized)
    {
        var filePath = doc.FilePath?.Replace('\\', '/');
        return string.Equals(filePath, normalized, StringComparison.OrdinalIgnoreCase)
            || (filePath?.EndsWith("/" + normalized.TrimStart('/'), StringComparison.OrdinalIgnoreCase) ?? false)
            || string.Equals(doc.Name, raw, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<ReferenceHit> BuildReferenceHitAsync(ReferenceLocation loc, CancellationToken ct)
    {
        var span = loc.Location.GetLineSpan();
        var lineIndex = span.StartLinePosition.Line;
        var text = await loc.Document.GetTextAsync(ct).ConfigureAwait(false);
        var lineText = lineIndex >= 0 && lineIndex < text.Lines.Count ? text.Lines[lineIndex].ToString().Trim() : string.Empty;
        var path = loc.Document.FilePath ?? loc.Document.Name;
        var isGenerated = path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase);
        return new ReferenceHit(path, lineIndex + 1, loc.Document.Project.Name, lineText, isGenerated);
    }

    private static CallerHit ToCallerHit(Solution solution, SymbolCallerInfo caller)
    {
        var loc = caller.Locations.FirstOrDefault(static l => l.IsInSource)
            ?? caller.CallingSymbol.Locations.FirstOrDefault(static l => l.IsInSource);
        var span = loc?.GetLineSpan() ?? default;
        var doc = loc?.SourceTree is { } tree ? solution.GetDocument(tree) : null;
        return new CallerHit(
            GetSymbolId(caller.CallingSymbol),
            caller.CallingSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            span.Path ?? doc?.FilePath ?? string.Empty,
            span.StartLinePosition.Line + 1,
            doc?.Project.Name ?? caller.CallingSymbol.ContainingAssembly?.Name ?? string.Empty);
    }

    private static SymbolSearchResult ToSearchResult(Solution solution, IEnumerable<ISymbol> symbols, int rawLimit)
    {
        var limit = Math.Clamp(rawLimit, 1, 500);
        var items = new List<SymbolHit>();
        var total = 0;
        foreach (var sym in symbols)
        {
            var loc = sym.Locations.FirstOrDefault(static l => l.IsInSource);
            var projectName = loc?.SourceTree is { } tree ? solution.GetDocument(tree)?.Project.Name ?? string.Empty : string.Empty;
            if (!TryToHit(sym, projectName, out var hit))
            {
                continue;
            }

            total++;
            if (items.Count < limit)
            {
                items.Add(hit);
            }
        }

        return new SymbolSearchResult(items, total, total > items.Count);
    }
}
