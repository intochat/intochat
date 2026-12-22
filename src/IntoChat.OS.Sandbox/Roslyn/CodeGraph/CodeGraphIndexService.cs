using System.Collections.Concurrent;
using System.Collections.Frozen;
using IntoChat.OS.Capabilities.Storage.Confinement;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class CodeGraphIndexService
{
    public const int MaxIndexedFiles = 2000;
    public const long MaxFileSizeBytes = 1024 * 1024;

    public static readonly FrozenSet<string> SkippedDirectories = FrozenSet.ToFrozenSet(
        ["bin", "obj", ".git", ".vs", ".idea", "node_modules", "TestResults", "packages", "dist", "build"],
        StringComparer.OrdinalIgnoreCase);

    public static readonly FrozenSet<string> SensitiveSegments = FrozenSet.ToFrozenSet(
        [".env", ".ssh", ".gnupg", "secrets", "credentials"],
        StringComparer.OrdinalIgnoreCase);

    private readonly IOptions<RoslynModuleOptions> _options;
    private readonly ConcurrentDictionary<string, RepositoryIndex> _indexes = new(StringComparer.OrdinalIgnoreCase);

    public CodeGraphIndexService(IOptions<RoslynModuleOptions> options) => _options = options;

    public CodeGraphIndexService WithOverrides(string[]? allowedRoots, Dictionary<string, string>? repositories)
    {
        if (allowedRoots is null && repositories is null)
        {
            return this;
        }

        var merged = new RoslynModuleOptions
        {
            SolutionPath = _options.Value.SolutionPath,
            WorkspaceKey = _options.Value.WorkspaceKey,
            AllowedRoots = allowedRoots is { Length: > 0 } ? allowedRoots : _options.Value.AllowedRoots,
            Repositories = repositories is { Count: > 0 } ? repositories : _options.Value.Repositories,
        };
        return new CodeGraphIndexService(global::Microsoft.Extensions.Options.Options.Create(merged));
    }

    public Task<CodeIndexStatus> IndexRepositoryAsync(string repoPathOrId, bool force, CancellationToken ct)
    {
        var (repoId, root) = ResolveRepository(repoPathOrId);
        var index = _indexes.GetOrAdd(root, static _ => new RepositoryIndex());
        var prevFiles = index.FileCount;
        var snap = index.Refresh(root, ct, force);
        return Task.FromResult(new CodeIndexStatus(repoId, index.FileCount, snap.Symbols.Count, force || prevFiles != index.FileCount));
    }

    public Task<CodeSymbolSearchResult> SearchSymbolsAsync(string repoPathOrId, string query, int limit, CancellationToken ct)
    {
        var (repoId, root) = ResolveRepository(repoPathOrId);
        var snap = _indexes.GetOrAdd(root, static _ => new RepositoryIndex()).Refresh(root, ct);
        var clamped = Math.Clamp(limit, 1, 200);
        var matches = snap.Symbols
            .Select(s => (Symbol: s, Score: ScoreSymbol(s.Name, query)))
            .Where(static x => x.Score > 0)
            .OrderByDescending(static x => x.Score)
            .ThenBy(static x => x.Symbol.Name, StringComparer.Ordinal)
            .ToArray();
        var items = matches.Take(clamped).Select(static x => x.Symbol).ToArray();
        return Task.FromResult(new CodeSymbolSearchResult(repoId, items, matches.Length, matches.Length > items.Length));
    }

    public async Task<CodeFileOutline> FileOutlineAsync(string repoPathOrId, string relativeFilePath, CancellationToken ct)
    {
        var (repoId, root) = ResolveRepository(repoPathOrId);
        if (Path.IsPathRooted(relativeFilePath) || relativeFilePath.Contains("..", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Path '{relativeFilePath}' is not allowed inside repository '{repoId}'.");
        }

        try
        {
            var fullPath = PathConfinement.ResolveUnder(root, relativeFilePath, refuseLinks: true);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"File '{relativeFilePath}' does not exist.", fullPath);
            }

            var text = await File.ReadAllTextAsync(fullPath, ct).ConfigureAwait(false);
            var parsed = CodeGraphSyntaxWalker.ParseSourceFile(relativeFilePath.Replace('\\', '/'), text, ct);
            return new CodeFileOutline(repoId, parsed.RelativePath, parsed.Namespace, parsed.Outline);
        }
        catch (ConfinementDenied ex)
        {
            throw new UnauthorizedAccessException(ex.Message, ex);
        }
    }

    public Task<CodeCallersResult> FindCallersAsync(string repoPathOrId, string symbolName, int limit, CancellationToken ct)
    {
        var (repoId, root) = ResolveRepository(repoPathOrId);
        var snap = _indexes.GetOrAdd(root, static _ => new RepositoryIndex()).Refresh(root, ct);
        var target = symbolName.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? symbolName;
        var clamped = Math.Clamp(limit, 1, 200);
        var matches = snap.Calls.Where(c => MatchesCallee(c.CalleeExpression, symbolName, target)).ToArray();
        var items = matches.Take(clamped).ToArray();
        return Task.FromResult(new CodeCallersResult(repoId, symbolName, items, matches.Length, matches.Length > items.Length));
    }

    private (string RepoId, string Root) ResolveRepository(string repoPathOrId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoPathOrId);
        var opts = _options.Value;
        if (opts.Repositories.TryGetValue(repoPathOrId, out var mapped))
        {
            var resolved = Path.GetFullPath(mapped);
            EnsureAllowedRoot(resolved, opts.AllowedRoots);
            return (repoPathOrId, resolved);
        }

        var full = Path.GetFullPath(repoPathOrId);
        EnsureAllowedRoot(full, opts.AllowedRoots);
        return (repoPathOrId, full);
    }

    private static void EnsureAllowedRoot(string candidate, string[] allowedRoots)
    {
        foreach (var root in allowedRoots)
        {
            if (PathConfinement.IsInside(candidate, Path.GetFullPath(root)))
            {
                return;
            }
        }

        throw new UnauthorizedAccessException($"Repository '{candidate}' is outside configured allowed roots.");
    }

    private static int ScoreSymbol(string name, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 1;
        }

        if (string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return 75;
        }

        return MatchesCamelHumps(name, query) ? 50 : 0;
    }

    private static bool MatchesCamelHumps(string name, string query)
    {
        var caps = new string([.. name.Where(char.IsUpper)]);
        return caps.Length > 0 && caps.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesCallee(string expr, string fullTarget, string shortTarget)
        => string.Equals(expr, fullTarget, StringComparison.Ordinal)
            || string.Equals(expr, shortTarget, StringComparison.Ordinal)
            || expr.EndsWith("." + shortTarget, StringComparison.Ordinal);
}
