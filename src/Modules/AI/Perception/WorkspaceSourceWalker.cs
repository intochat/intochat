namespace IntoChat.OS.Modules.AI.Perception;

internal static class WorkspaceSourceWalker
{
    internal static readonly string[] IgnoredDirectories =
    [
        "bin", "obj", "artifacts", ".git", "node_modules", ".dart_tool", ".vs", ".idea", "TestResults"
    ];

    public static IEnumerable<string> EnumerateFiles(
        string root,
        int maxDepth,
        int maxFiles,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            yield break;
        }

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        var yielded = 0;

        while (queue.Count > 0 && yielded < maxFiles)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();

            foreach (var file in SafeEnumerateFiles(dir))
            {
                yield return file;
                yielded++;
                if (yielded >= maxFiles)
                {
                    yield break;
                }
            }

            if (depth >= maxDepth)
            {
                continue;
            }

            foreach (var sub in SafeEnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (!IgnoredDirectories.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    queue.Enqueue((sub, depth + 1));
                }
            }
        }
    }

    private static IEnumerable<string> SafeEnumerateFiles(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
