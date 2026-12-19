using System.Collections.Concurrent;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class RepositoryIndex
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, (long Ticks, long Length, CodeGraphSyntaxWalker.ParsedSourceFile Parsed)> _files =
        new(StringComparer.Ordinal);
    private CodeGraphSyntaxWalker.RepositorySnapshot _snapshot = new([], []);

    public int FileCount
    {
        get { lock (_sync) { return _files.Count; } }
    }

    public CodeGraphSyntaxWalker.RepositorySnapshot Refresh(string repoRoot, CancellationToken ct, bool force = false)
    {
        var discovered = EnumerateCSharpFiles(repoRoot, ct);
        lock (_sync)
        {
            var seen = new HashSet<string>(discovered.Count, StringComparer.Ordinal);
            var toParse = CollectStaleFiles(discovered, seen, force);
            var removed = _files.Keys.Where(key => !seen.Contains(key)).ToArray();
            if (toParse.Count == 0 && removed.Length == 0)
            {
                return _snapshot;
            }

            foreach (var gone in removed)
            {
                _files.Remove(gone);
            }

            ParseChangedFiles(toParse, ct);
            return RebuildSnapshot();
        }
    }

    private List<(string RelativePath, string FullPath, long Ticks, long Length)> CollectStaleFiles(
        List<(string RelativePath, string FullPath, long Ticks, long Length)> discovered,
        HashSet<string> seen,
        bool force)
    {
        var toParse = new List<(string RelativePath, string FullPath, long Ticks, long Length)>();
        foreach (var item in discovered)
        {
            seen.Add(item.RelativePath);
            if (force || !_files.TryGetValue(item.RelativePath, out var cached) || cached.Ticks != item.Ticks || cached.Length != item.Length)
            {
                toParse.Add(item);
            }
        }

        return toParse;
    }

    private void ParseChangedFiles(List<(string RelativePath, string FullPath, long Ticks, long Length)> toParse, CancellationToken ct)
    {
        if (toParse.Count == 0)
        {
            return;
        }

        var parsedBatch = new ConcurrentBag<(string RelativePath, long Ticks, long Length, CodeGraphSyntaxWalker.ParsedSourceFile Parsed)>();
        Parallel.ForEach(toParse, new ParallelOptions { CancellationToken = ct }, file =>
        {
            var text = File.ReadAllText(file.FullPath);
            var parsed = CodeGraphSyntaxWalker.ParseSourceFile(file.RelativePath, text, ct);
            parsedBatch.Add((file.RelativePath, file.Ticks, file.Length, parsed));
        });

        foreach (var entry in parsedBatch)
        {
            _files[entry.RelativePath] = (entry.Ticks, entry.Length, entry.Parsed);
        }
    }

    private CodeGraphSyntaxWalker.RepositorySnapshot RebuildSnapshot()
    {
        var ordered = _files.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => kv.Value.Parsed).ToArray();
        _snapshot = new CodeGraphSyntaxWalker.RepositorySnapshot(
            [.. ordered.SelectMany(static f => f.Symbols)],
            [.. ordered.SelectMany(static f => f.Calls)]);
        return _snapshot;
    }

    private static List<(string RelativePath, string FullPath, long Ticks, long Length)> EnumerateCSharpFiles(
        string repoRoot,
        CancellationToken ct)
    {
        var results = new List<(string RelativePath, string FullPath, long Ticks, long Length)>();
        var stack = new Stack<string>();
        stack.Push(repoRoot);
        while (stack.Count > 0 && results.Count < CodeGraphIndexService.MaxIndexedFiles)
        {
            ct.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();
            EnqueueSubdirectories(currentDir, stack);
            CollectDirectoryFiles(repoRoot, currentDir, results);
        }

        return results;
    }

    private static void EnqueueSubdirectories(string currentDir, Stack<string> stack)
    {
        foreach (var subDir in TryEnumerateDirectories(currentDir))
        {
            var dirName = Path.GetFileName(subDir);
            if (!CodeGraphIndexService.SkippedDirectories.Contains(dirName) && !CodeGraphIndexService.SensitiveSegments.Contains(dirName))
            {
                stack.Push(subDir);
            }
        }
    }

    private static void CollectDirectoryFiles(
        string repoRoot,
        string currentDir,
        List<(string RelativePath, string FullPath, long Ticks, long Length)> results)
    {
        foreach (var filePath in TryEnumerateFiles(currentDir))
        {
            if (results.Count >= CodeGraphIndexService.MaxIndexedFiles)
            {
                break;
            }

            if (IsGeneratedFileName(filePath))
            {
                continue;
            }

            var info = new FileInfo(filePath);
            if (info.Exists && info.Length <= CodeGraphIndexService.MaxFileSizeBytes)
            {
                var relative = Path.GetRelativePath(repoRoot, filePath).Replace('\\', '/');
                results.Add((relative, filePath, info.LastWriteTimeUtc.Ticks, info.Length));
            }
        }
    }

    private static IEnumerable<string> TryEnumerateDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static IEnumerable<string> TryEnumerateFiles(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.cs");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static bool IsGeneratedFileName(string path)
        => path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase);
}
