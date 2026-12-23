using System.IO.Enumeration;

namespace IntoChat.Modules.AI.Resonance.Application;

internal static class RepoFileEnumerator
{
    internal static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", ".git", "node_modules", ".dart_tool", ".vs", ".idea", "TestResults"
    };

    public static IEnumerable<string> EnumerateFiles(string root, int maxDepth, int maxFiles, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            yield break;
        }

        var enumerable = new FileSystemEnumerable<string>(
            root,
            static (ref FileSystemEntry entry) => entry.ToFullPath(),
            new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = maxDepth, IgnoreInaccessible = true })
        {
            ShouldRecursePredicate = static (ref FileSystemEntry entry) => !IgnoredDirectories.Contains(entry.FileName.ToString()),
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory
        };

        var count = 0;
        foreach (var file in enumerable)
        {
            ct.ThrowIfCancellationRequested();
            yield return file;
            if (++count >= maxFiles)
            {
                yield break;
            }
        }
    }
}
