using DigitalBrain;

namespace IntoChat.OS.Modules.Apps.DevBox;

public static class DevBoxKeyCodec
{
    private const string WorktreeDelimiter = "::wt::";

    public static string NormalizeDevBoxKey(string? devBoxKey)
        => string.IsNullOrWhiteSpace(devBoxKey) ? "main" : devBoxKey.Trim();

    public static string SubTwinKey(string? devBoxKey, string? worktreeId = null)
    {
        var root = NormalizeDevBoxKey(devBoxKey);
        return string.IsNullOrWhiteSpace(worktreeId)
            ? root
            : $"{root}{WorktreeDelimiter}{worktreeId.Trim()}";
    }

    public static (string DevBoxKey, string? WorktreeId) ParseSubTwinKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return ("main", null);
        }

        var idx = key.IndexOf(WorktreeDelimiter, StringComparison.Ordinal);
        if (idx < 0)
        {
            return (key.Trim(), null);
        }

        var root = idx == 0 ? "main" : key[..idx].Trim();
        var wt = key[(idx + WorktreeDelimiter.Length)..].Trim();
        return (root, string.IsNullOrEmpty(wt) ? null : wt);
    }
}

public static class DevBoxBrainExtensions
{
    public static IDevBox DevBox(this IBrain brain, string key = "main")
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<IDevBox>(DevBoxKeyCodec.NormalizeDevBoxKey(key));
    }

    public static IRoslynSolution DevBoxRoslyn(this IBrain brain, string devBoxKey = "main", string? worktreeId = null)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey(devBoxKey, worktreeId));
    }

    public static IAspireHost DevBoxAspire(this IBrain brain, string devBoxKey = "main", string? worktreeId = null)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<IAspireHost>(DevBoxKeyCodec.SubTwinKey(devBoxKey, worktreeId));
    }

    public static IRoslynSolution Roslyn(this IDevBox devBox, IBrain brain, string devBoxKey = "main", string? worktreeId = null)
    {
        ArgumentNullException.ThrowIfNull(devBox);
        ArgumentNullException.ThrowIfNull(brain);
        return brain.DevBoxRoslyn(devBoxKey, worktreeId);
    }

    public static IAspireHost Aspire(this IDevBox devBox, IBrain brain, string devBoxKey = "main", string? worktreeId = null)
    {
        ArgumentNullException.ThrowIfNull(devBox);
        ArgumentNullException.ThrowIfNull(brain);
        return brain.DevBoxAspire(devBoxKey, worktreeId);
    }
}
