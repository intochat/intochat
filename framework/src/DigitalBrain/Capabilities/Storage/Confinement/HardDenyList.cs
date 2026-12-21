namespace DigitalBrain.Capabilities.Storage.Confinement;

public static class HardDenyList
{
    private static readonly string[] DefaultSegments = [".ssh", ".aws", ".gnupg", ".digitalbrain"];
    private static string[] _segments = LoadInitialSegments();

    public static string[] Segments => Volatile.Read(ref _segments);

    public static void RegisterSegments(params ReadOnlySpan<string> segments)
    {
        if (segments.IsEmpty) { return; }
        while (true)
        {
            var current = Volatile.Read(ref _segments);
            var set = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
            var added = false;
            foreach (var segment in segments)
            {
                if (!string.IsNullOrWhiteSpace(segment) && set.Add(segment.Trim()))
                {
                    added = true;
                }
            }
            if (!added) { return; }
            var next = set.ToArray();
            if (Interlocked.CompareExchange(ref _segments, next, current) == current) { return; }
        }
    }

    public static IReadOnlyList<string> For(PathFlavor flavor, string? osStateDir, string? secretsDir)
    {
        var list = new List<string>();
        if (flavor == PathFlavor.Windows)
        {
            list.Add(@"C:\Windows");
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(windows)) { list.Add(windows); }
        }
        else
        {
            list.AddRange(["/etc", "/proc", "/sys", "/dev", "/boot"]);
        }

        if (!string.IsNullOrWhiteSpace(osStateDir)) { list.Add(osStateDir); }
        if (!string.IsNullOrWhiteSpace(secretsDir)) { list.Add(secretsDir); }
        AddDefaultStateHomeDirectories(list, flavor);
        return list;
    }

    private static void AddDefaultStateHomeDirectories(List<string> list, PathFlavor flavor)
    {
        if (flavor != PathConfinement.Current)
        {
            return;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            return;
        }

        list.Add(Path.Combine(userProfile, ".digitalbrain"));
        list.Add(Path.Combine(userProfile, ".digitalbrain", "secrets"));
    }

    private static string[] LoadInitialSegments()
    {
        var set = new HashSet<string>(DefaultSegments, StringComparer.OrdinalIgnoreCase);
        var env = Environment.GetEnvironmentVariable("DIGITALBRAIN_HARD_DENY_SEGMENTS");
        if (!string.IsNullOrWhiteSpace(env))
        {
            foreach (var part in env.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                set.Add(part);
            }
        }
        return [.. set];
    }
}
