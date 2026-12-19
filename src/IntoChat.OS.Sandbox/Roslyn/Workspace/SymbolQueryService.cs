using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal static partial class SymbolQueryService
{
    public static async Task<SymbolSearchResult> FindSymbolsAsync(Solution solution, SymbolSearch query, CancellationToken ct)
    {
        var items = new List<SymbolHit>();
        var total = 0;
        var limit = Math.Clamp(query.Limit, 1, 200);
        foreach (var project in solution.Projects.Where(static p => p.SupportsCompilation))
        {
            var declarations = await SymbolFinder.FindDeclarationsAsync(project, query.Query, ignoreCase: true, SymbolFilter.TypeAndMember, ct)
                .ConfigureAwait(false);
            foreach (var symbol in declarations)
            {
                if (!MatchesPathFilter(symbol, query.Path) || (!query.IncludeLocals && symbol.DeclaredAccessibility == Accessibility.Private && symbol.Kind == SymbolKind.Local))
                {
                    continue;
                }

                total++;
                if (items.Count < limit && TryToHit(symbol, project.Name, out var hit))
                {
                    items.Add(hit);
                }
            }
        }

        return new SymbolSearchResult(items, total, total > items.Count);
    }

    public static async Task<ReferenceSearchResult> ReferencesAsync(Solution solution, ReferenceSearch query, CancellationToken ct)
    {
        var symbol = await ResolveSymbolOrThrowAsync(solution, query.SymbolId, ct).ConfigureAwait(false);
        var refs = await SymbolFinder.FindReferencesAsync(symbol, solution, ct).ConfigureAwait(false);
        var limit = Math.Clamp(query.Limit, 1, 500);
        var hits = new List<ReferenceHit>();
        var total = 0;
        foreach (var loc in refs.SelectMany(static r => r.Locations))
        {
            total++;
            if (hits.Count < limit)
            {
                hits.Add(await BuildReferenceHitAsync(loc, ct).ConfigureAwait(false));
            }
        }

        return new ReferenceSearchResult(query.SymbolId, hits, total, total > hits.Count);
    }

    public static async Task<DiagnosticsResult> DiagnosticsAsync(Solution solution, DiagnosticsQuery query, CancellationToken ct)
    {
        var docs = SelectDiagnosticDocuments(solution, query);
        var limit = Math.Clamp(query.Limit, 1, 500);
        var all = await CollectDiagnosticsAsync(solution, docs, query.Project, ct).ConfigureAwait(false);
        var errors = all.Count(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
        var warnings = all.Count(static d => string.Equals(d.Severity, "Warning", StringComparison.OrdinalIgnoreCase));
        var items = all.Take(limit).ToArray();
        return new DiagnosticsResult(items, errors, warnings, all.Count > items.Length, all.Count);
    }

    public static async Task<CallersResult> CallersAsync(Solution solution, CallersQuery query, CancellationToken ct)
    {
        var symbol = await ResolveSymbolOrThrowAsync(solution, query.SymbolId, ct).ConfigureAwait(false);
        var callers = await SymbolFinder.FindCallersAsync(symbol, solution, ct).ConfigureAwait(false);
        var limit = Math.Clamp(query.Limit, 1, 500);
        var hits = new List<CallerHit>();
        var total = 0;
        foreach (var caller in callers.Where(static c => c.IsDirect))
        {
            total++;
            if (hits.Count < limit)
            {
                hits.Add(ToCallerHit(solution, caller));
            }
        }

        return new CallersResult(query.SymbolId, hits, total, total > hits.Count);
    }

    public static async Task<SymbolSearchResult> ImplementationsAsync(Solution solution, ImplementationsQuery query, CancellationToken ct)
    {
        var symbol = await ResolveSymbolOrThrowAsync(solution, query.SymbolId, ct).ConfigureAwait(false);
        var impls = await SymbolFinder.FindImplementationsAsync(symbol, solution, cancellationToken: ct).ConfigureAwait(false);
        return ToSearchResult(solution, impls, query.Limit);
    }

    public static async Task<SymbolSearchResult> DerivedAsync(Solution solution, DerivedQuery query, CancellationToken ct)
    {
        var symbol = await ResolveSymbolOrThrowAsync(solution, query.SymbolId, ct).ConfigureAwait(false);
        if (symbol is not INamedTypeSymbol typeSymbol)
        {
            return new SymbolSearchResult([], 0, false);
        }

        IEnumerable<INamedTypeSymbol> derived = typeSymbol.TypeKind == TypeKind.Interface
            ? await SymbolFinder.FindDerivedInterfacesAsync(typeSymbol, solution, cancellationToken: ct).ConfigureAwait(false)
            : await SymbolFinder.FindDerivedClassesAsync(typeSymbol, solution, cancellationToken: ct).ConfigureAwait(false);
        return ToSearchResult(solution, derived, query.Limit);
    }
}
