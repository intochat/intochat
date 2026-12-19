using IntoChat.OS.Modules.Apps.Session;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal static class CodebaseWorktreeOperations
{
    public static async Task<string?> ResolveRepositoryAsync(
        CodebaseSessionPorts ports, IConfiguration? configuration, string requested, ILogger? logger, CancellationToken ct)
    {
        if (Directory.Exists(requested)) { return Path.GetFullPath(requested); }
        var configured = configuration?["IntoChatOS:Repositories:os"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)
            && string.Equals(Path.GetFileName(configured.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), requested, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(configured);
        }
        if (ports.Workbench is { } workbench)
        {
            try
            {
                var worktrees = await workbench.ListWorktrees(ct).ConfigureAwait(false);
                var match = worktrees.FirstOrDefault(w => string.Equals(w.RepositoryPath, requested, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(w.WorktreePath, requested, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(w.WorktreeId, requested, StringComparison.OrdinalIgnoreCase));
                if (match is not null) { return Directory.Exists(match.WorktreePath) ? Path.GetFullPath(match.WorktreePath) : match.RepositoryPath; }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger?.LogDebug(error, "Listing worktrees for a repository alias failed.");
            }
        }
        return null;
    }

    public static string? NormalizeSolution(string? solutionPath, string repository)
    {
        if (string.IsNullOrWhiteSpace(solutionPath)) { return null; }
        var clean = solutionPath.Trim();
        var candidate = Path.IsPathRooted(clean) ? clean : Path.Combine(repository, clean);
        return CodebaseSessionProjection.IsWithin(repository, candidate) ? clean.Replace('\\', '/') : null;
    }

    public static string[] ReadTreeFiles(string repository, ILogger? logger)
    {
        try
        {
            var files = new List<string>();
            foreach (var file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories))
            {
                if (files.Count >= CodebaseSessionProjection.MaxTreeNodes) { break; }
                var relative = Path.GetRelativePath(repository, file).Replace('\\', '/');
                if (!relative.StartsWith(".git/", StringComparison.OrdinalIgnoreCase)) { files.Add(relative); }
            }
            return [.. files];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger?.LogDebug(error, "Reading the tree of {Repository} failed.", repository);
            return [];
        }
    }

    public static CodebaseFileLine[] ExcerptLines(string? text, int? aroundLine, int radius)
    {
        if (string.IsNullOrEmpty(text)) { return []; }
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var bounded = Math.Clamp(radius, 1, 200);
        var start = aroundLine is { } line && line > 0 ? Math.Max(1, line - bounded) : 1;
        var end = aroundLine is { } around && around > 0 ? Math.Min(lines.Length, around + bounded) : Math.Min(lines.Length, bounded * 2);
        var list = new List<CodebaseFileLine>();
        for (var i = start; i <= end; i++) { list.Add(new CodebaseFileLine(i, lines[i - 1])); }
        return [.. list];
    }

    public static CodebaseSelectionKind? ParseSelectionKind(string kind)
        => kind.Trim().ToLowerInvariant() switch
        {
            "none" => CodebaseSelectionKind.None,
            "file" => CodebaseSelectionKind.File,
            "symbol" => CodebaseSelectionKind.Symbol,
            "diagnostic" or "diag" => CodebaseSelectionKind.Diagnostic,
            "diff" or "diff-hunk" or "diffhunk" or "hunk" => CodebaseSelectionKind.DiffHunk,
            "task" or "work" => CodebaseSelectionKind.Task,
            _ => null,
        };
}
