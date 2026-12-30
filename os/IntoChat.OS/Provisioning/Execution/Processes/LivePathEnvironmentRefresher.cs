namespace IntoChat.Host.Execution;

public static class LivePathEnvironmentRefresher
{
    public static IReadOnlyList<string> CollectLiveSearchDirectories(params ReadOnlySpan<string?> extraSearchDirectories)
        => CollectLiveSearchDirectories(getEnvironmentVariable: null, extraSearchDirectories);

    public static IReadOnlyList<string> CollectLiveSearchDirectories(
        Func<string, string?>? getEnvironmentVariable,
        params ReadOnlySpan<string?> extraSearchDirectories)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var dirs = new List<string>();
        var pathValue = getEnvironmentVariable is not null
            ? getEnvironmentVariable("PATH")
            : Environment.GetEnvironmentVariable("PATH");
        AddPathList(pathValue, seen, dirs, requireExisting: true);
        if (getEnvironmentVariable is null)
        {
            AddPlatformTargetPaths(seen, dirs);
        }

        AddWellKnownToolDirectories(seen, dirs);
        foreach (var extra in extraSearchDirectories)
        {
            AddDirectory(extra, seen, dirs, requireExisting: true);
        }

        return dirs;
    }

    public static void RefreshChildPath(
        IDictionary<string, string?> environment,
        params ReadOnlySpan<string?> extraSearchDirectories)
        => RefreshChildPath(environment, getEnvironmentVariable: null, extraSearchDirectories);

    public static void RefreshChildPath(
        IDictionary<string, string?> environment,
        Func<string, string?>? getEnvironmentVariable,
        params ReadOnlySpan<string?> extraSearchDirectories)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var pathKey = FindPathKey(environment.Keys);
        _ = environment.TryGetValue(pathKey, out var existingPath);
        environment[pathKey] = BuildMergedPathValue(existingPath, getEnvironmentVariable, extraSearchDirectories);
    }

    public static string BuildMergedPathValue(
        string? existingPath,
        params ReadOnlySpan<string?> extraSearchDirectories)
        => BuildMergedPathValue(existingPath, getEnvironmentVariable: null, extraSearchDirectories);

    public static string BuildMergedPathValue(
        string? existingPath,
        Func<string, string?>? getEnvironmentVariable,
        params ReadOnlySpan<string?> extraSearchDirectories)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var dirs = new List<string>();
        AddPathList(existingPath, seen, dirs, requireExisting: false);
        foreach (var dir in CollectLiveSearchDirectories(getEnvironmentVariable, extraSearchDirectories))
        {
            AddDirectory(dir, seen, dirs, requireExisting: false);
        }

        return string.Join(Path.PathSeparator, dirs);
    }

    public static IReadOnlyList<string> GetWellKnownToolDirectories()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new List<string>(8);
        AddUserToolDirs(candidates, userProfile, localAppData);
        if (!OperatingSystem.IsWindows())
        {
            candidates.Add("/opt/homebrew/bin");
            candidates.Add("/usr/local/bin");
        }

        return candidates;
    }

    private static void AddUserToolDirs(List<string> candidates, string userProfile, string localAppData)
    {
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            candidates.Add(Path.Combine(userProfile, ".dotnet", "tools"));
            candidates.Add(OperatingSystem.IsWindows()
                ? Path.Combine(userProfile, "scoop", "shims")
                : Path.Combine(userProfile, ".local", "bin"));
        }

        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(localAppData))
        {
            candidates.Add(Path.Combine(localAppData, "Microsoft", "WinGet", "Links"));
        }
    }

    private static void AddPlatformTargetPaths(HashSet<string> seen, List<string> dirs)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        AddPathList(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User), seen, dirs, requireExisting: true);
        AddPathList(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine), seen, dirs, requireExisting: true);
    }

    private static void AddWellKnownToolDirectories(HashSet<string> seen, List<string> dirs)
    {
        foreach (var directory in GetWellKnownToolDirectories())
        {
            AddDirectory(directory, seen, dirs, requireExisting: true);
        }
    }

    private static string FindPathKey(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            if (string.Equals(key, "PATH", StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        return "PATH";
    }

    private static void AddPathList(string? pathList, HashSet<string> seen, List<string> dirs, bool requireExisting)
    {
        if (string.IsNullOrWhiteSpace(pathList))
        {
            return;
        }

        foreach (var segment in pathList.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            AddDirectory(segment, seen, dirs, requireExisting);
        }
    }

    private static void AddDirectory(string? raw, HashSet<string> seen, List<string> dirs, bool requireExisting)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var dir = raw.Trim().Trim('"');
        if (dir.Length > 0 && seen.Add(dir) && (!requireExisting || System.IO.Directory.Exists(dir)))
        {
            dirs.Add(dir);
        }
    }
}
