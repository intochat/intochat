namespace IntoChat.LocalSetup;

public static class LauncherStepFlags
{
    public const string StageOsStepName = "stage-os";
    public const string PackageDesktopStepName = "package-desktop";
    public const string PackageMobileStepName = "package-mobile";
    public const string PackageReleaseStepName = "package-release";
    public const string PackageDryRunStepName = "package-dry-run";

    public static readonly IReadOnlyDictionary<string, Func<string, string>> PackageValues = new Dictionary<string, Func<string, string>>(StringComparer.Ordinal)
    {
        ["--platform"] = static v => $"--Release:Platform={v}",
        ["--rid"] = static v => $"--Release:Platform={v}",
        ["--version"] = static v => $"--Release:Version={v}",
        ["--output"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["--output-dir"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["-o"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["--bundle-dir"] = static v => $"--Release:BundleDir={Path.GetFullPath(v)}",
        ["--channel"] = static v => $"--Release:Channel={v}",
    };

    public static readonly IReadOnlyDictionary<string, string> PackageSwitches = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--skip-flutter"] = "--Release:SkipFlutter=true",
        ["--skip-shell"] = "--Release:SkipFlutter=true",
    };

    public static readonly IReadOnlyDictionary<string, Func<string, string>> PackageOsValues = new Dictionary<string, Func<string, string>>(StringComparer.Ordinal)
    {
        ["--platform"] = static v => $"--Release:Platform={v}",
        ["--rid"] = static v => $"--Release:Platform={v}",
        ["--arch"] = static v => $"--Release:Platform={(v.Contains("arm64", StringComparison.OrdinalIgnoreCase) || v.Contains("aarch64", StringComparison.OrdinalIgnoreCase) ? "sovereign-arm64" : "sovereign-x64")}",
        ["--profile"] = static v => $"--Release:Profile={v}",
        ["--version"] = static v => $"--Release:Version={v.TrimStart('v', 'V')}",
        ["--output"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["--output-dir"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["-o"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
    };

    public static readonly IReadOnlyDictionary<string, Func<string, string>> BootValues = new Dictionary<string, Func<string, string>>(StringComparer.Ordinal)
    {
        ["--mode"] = static v => $"--Release:BootMode={v}",
        ["--arch"] = static v => $"--Release:Architecture={v}",
        ["--platform"] = static v => $"--Release:Architecture={v}",
        ["--gpu-passthrough"] = static v => $"--Release:GpuPassthroughBdf={v}",
    };

    public static readonly IReadOnlyDictionary<string, string> BootSwitches = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--dry-run"] = "--Release:DryRun=true",
        ["--require-all-invariants"] = "--Release:RequireAllInvariants=true",
    };

    public static List<string> Translate(
        string[] rawArgs,
        IReadOnlyDictionary<string, Func<string, string>> valueFlags,
        IReadOnlyDictionary<string, string>? switchFlags = null)
    {
        ArgumentNullException.ThrowIfNull(rawArgs);
        ArgumentNullException.ThrowIfNull(valueFlags);
        var translated = new List<string>();
        for (var i = 0; i < rawArgs.Length; i++)
        {
            var key = rawArgs[i].ToLowerInvariant();
            if (valueFlags.TryGetValue(key, out var mapValue) && i + 1 < rawArgs.Length)
            {
                translated.Add(mapValue(rawArgs[++i]));
            }
            else if (switchFlags is not null && switchFlags.TryGetValue(key, out var mappedSwitch))
            {
                translated.Add(mappedSwitch);
            }
            else
            {
                translated.Add(rawArgs[i]);
            }
        }

        return translated;
    }
}
