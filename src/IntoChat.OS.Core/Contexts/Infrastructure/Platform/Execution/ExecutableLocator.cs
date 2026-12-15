namespace IntoChat.OS.Host.Execution;

/// <summary>
/// Resolves bare command names (e.g. <c>flutter</c>, <c>dotnet</c>, <c>docker</c>) against <c>PATH</c> and
/// <c>PATHEXT</c> so Win32 <c>CreateProcessW</c> (<c>UseShellExecute = false</c>) always receives an absolute
/// executable or batch path (preventing <c>%~dp0</c> resolution against a different <c>WorkingDirectory</c>).
/// </summary>
public static class ExecutableLocator
{
    private static readonly string[] DefaultWindowsExtensions = [".exe", ".cmd", ".bat", ".com"];

    public static string Resolve(string commandOrPath, params ReadOnlySpan<string?> extraSearchDirectories)
        => TryResolve(commandOrPath, out var resolved, extraSearchDirectories) ? resolved : commandOrPath.Trim().Trim('"');

    public static bool TryResolve(string? commandOrPath, out string absolutePath, params ReadOnlySpan<string?> extraSearchDirectories)
    {
        absolutePath = string.Empty;
        if (string.IsNullOrWhiteSpace(commandOrPath)) { return false; }

        var trimmed = commandOrPath.Trim().Trim('"');
        if (Path.IsPathRooted(trimmed)
            || trimmed.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || trimmed.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
        {
            var full = Path.GetFullPath(trimmed);
            if (File.Exists(full))
            {
                absolutePath = full;
                return true;
            }

            if (OperatingSystem.IsWindows() && !Path.HasExtension(full))
            {
                foreach (var ext in WindowsExtensions())
                {
                    if (File.Exists(full + ext))
                    {
                        absolutePath = full + ext;
                        return true;
                    }
                }
            }

            return false;
        }

        var candidates = (!OperatingSystem.IsWindows() || Path.HasExtension(trimmed))
            ? [trimmed]
            : WindowsExtensions().Select(ext => trimmed + ext).Append(trimmed).ToArray();

        foreach (var dir in CollectSearchDirectories(extraSearchDirectories))
        {
            foreach (var name in candidates)
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                {
                    absolutePath = Path.GetFullPath(candidate);
                    return true;
                }
            }
        }

        return false;
    }

    private static string[] WindowsExtensions()
    {
        var pathExt = Environment.GetEnvironmentVariable("PATHEXT");
        if (string.IsNullOrWhiteSpace(pathExt)) { return DefaultWindowsExtensions; }
        var parsed = pathExt
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static ext => ext.StartsWith('.'))
            .Select(static ext => ext.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return parsed.Length > 0 ? parsed : DefaultWindowsExtensions;
    }

    private static List<string> CollectSearchDirectories(ReadOnlySpan<string?> extraSearchDirectories)
    {
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var dirs = new List<string>();
        AddPathList(Environment.GetEnvironmentVariable("PATH"), seen, dirs);
        if (OperatingSystem.IsWindows())
        {
            AddPathList(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User), seen, dirs);
            AddPathList(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine), seen, dirs);
        }
        foreach (var extra in extraSearchDirectories) { AddDirectory(extra, seen, dirs); }
        return dirs;
    }

    private static void AddPathList(string? pathList, HashSet<string> seen, List<string> dirs)
    {
        if (string.IsNullOrWhiteSpace(pathList)) { return; }
        foreach (var segment in pathList.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            AddDirectory(segment, seen, dirs);
        }
    }

    private static void AddDirectory(string? raw, HashSet<string> seen, List<string> dirs)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return; }
        var dir = raw.Trim().Trim('"');
        if (dir.Length > 0 && seen.Add(dir) && Directory.Exists(dir)) { dirs.Add(dir); }
    }
}
