using System.Globalization;
using System.Text;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Host.Execution;

public static class PosixSandboxCommandBuilder
{
    private static readonly string[] SafePosixSystemPaths =
    [
        "/usr",
        "/bin",
        "/sbin",
        "/lib",
        "/lib64",
        "/etc/alternatives",
        "/etc/ssl",
        "/etc/ca-certificates",
    ];

    public static IReadOnlyDictionary<string, string> BuildCleanPosixEnvironment(
        ConfinementSpec spec,
        string tempDirectory)
        => ConfinedEnvironmentBuilder.BuildCleanPosixDictionary(spec, tempDirectory);

    public static bool IsBlockedSecretVariableName(string name)
        => ChildEnvironmentPolicy.IsBlockedSecretVariableName(name);

    public static IReadOnlyList<string> BuildBubblewrapArguments(ConfinementSpec spec, int? seccompFd = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkingDirectory);

        var args = CreateBubblewrapBaseArgs(seccompFd, spec.Network);
        AddBubblewrapSystemAndReadOnlyMounts(args, spec.ReadOnlyPaths);
        AddBubblewrapWritableMounts(args, spec);
        AppendBubblewrapEnvironment(args, BuildCleanPosixEnvironment(spec, "/tmp"));

        args.Add("--chdir");
        args.Add(spec.WorkingDirectory);
        args.Add("--");
        args.Add(spec.ExecutablePath);
        args.AddRange(spec.Arguments);
        return args;
    }

    public static string BuildSeatbeltProfile(ConfinementSpec spec, string tempDirectory)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);

        var sb = new StringBuilder();
        sb.Append("(version 1)\n(deny default)\n");
        sb.Append("(allow process-exec process-fork signal sysctl-read mach-lookup)\n");
        AppendSeatbeltReadablePaths(sb, spec, tempDirectory);
        AppendSeatbeltWritableAndGitDenyPaths(sb, spec, tempDirectory);
        AppendSeatbeltNetworkPolicy(sb, spec.Network);
        return sb.ToString();
    }

    public static IReadOnlyList<string> BuildSeatbeltArguments(ConfinementSpec spec, string tempDirectory)
    {
        var profile = BuildSeatbeltProfile(spec, tempDirectory);
        var args = new List<string>(4 + spec.Arguments.Count)
        {
            "-p",
            profile,
            spec.ExecutablePath,
        };
        args.AddRange(spec.Arguments);
        return args;
    }

    private static List<string> CreateBubblewrapBaseArgs(int? seccompFd, NetworkPolicy network)
    {
        var args = new List<string>
        {
            "--unshare-user", "--unshare-pid", "--unshare-ipc", "--unshare-uts",
            "--cap-drop", "ALL", "--die-with-parent", "--new-session",
            "--clearenv", "--proc", "/proc", "--dev", "/dev", "--tmpfs", "/tmp",
        };
        if (seccompFd is > 2)
        {
            args.Add("--seccomp");
            args.Add(seccompFd.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (network == NetworkPolicy.None)
        {
            args.Add("--unshare-net");
        }
        else
        {
            args.Add("--ro-bind-try");
            args.Add("/etc/resolv.conf");
            args.Add("/etc/resolv.conf");
        }

        return args;
    }

    private static void AddBubblewrapSystemAndReadOnlyMounts(List<string> args, IReadOnlyList<string> readOnlyPaths)
    {
        foreach (var sysPath in SafePosixSystemPaths)
        {
            args.Add("--ro-bind-try");
            args.Add(sysPath);
            args.Add(sysPath);
        }

        foreach (var ro in readOnlyPaths.Distinct(StringComparer.Ordinal))
        {
            args.Add("--ro-bind");
            args.Add(ro);
            args.Add(ro);
        }
    }

    private static void AddBubblewrapWritableMounts(List<string> args, ConfinementSpec spec)
    {
        var rwSet = new HashSet<string>(spec.ReadWritePaths, StringComparer.Ordinal) { spec.WorkingDirectory };
        foreach (var rw in rwSet.OrderBy(static p => p, StringComparer.Ordinal))
        {
            args.Add("--bind");
            args.Add(rw);
            args.Add(rw);

            var gitDir = CombineNormalized(rw, ".git");
            args.Add("--ro-bind-try");
            args.Add(gitDir);
            args.Add(gitDir);
        }
    }

    private static void AppendBubblewrapEnvironment(
        List<string> args,
        IReadOnlyDictionary<string, string> cleanEnv)
    {
        foreach (var (key, value) in cleanEnv)
        {
            args.Add("--setenv");
            args.Add(key);
            args.Add(value);
        }
    }

    private static void AppendSeatbeltReadablePaths(StringBuilder sb, ConfinementSpec spec, string tempDirectory)
    {
        sb.Append("(allow file-read*\n");
        sb.Append("  (subpath \"/usr\")\n  (subpath \"/bin\")\n  (subpath \"/sbin\")\n");
        sb.Append("  (subpath \"/System/Library\")\n  (subpath \"/Library/Frameworks\")\n");
        sb.Append("  (subpath \"/private/etc\")\n  (subpath \"/dev\")\n");

        var readable = new HashSet<string>(spec.ReadOnlyPaths, StringComparer.Ordinal)
        {
            spec.WorkingDirectory,
            tempDirectory,
        };
        foreach (var rw in spec.ReadWritePaths)
        {
            readable.Add(rw);
        }

        foreach (var path in readable.OrderBy(static p => p, StringComparer.Ordinal))
        {
            sb.Append("  (subpath \"").Append(EscapeSeatbeltString(path)).Append("\")\n");
        }

        sb.Append(")\n");
    }

    private static void AppendSeatbeltWritableAndGitDenyPaths(
        StringBuilder sb,
        ConfinementSpec spec,
        string tempDirectory)
    {
        sb.Append("(allow file-write*\n  (subpath \"").Append(EscapeSeatbeltString(tempDirectory)).Append("\")\n");
        var writable = new HashSet<string>(spec.ReadWritePaths, StringComparer.Ordinal) { spec.WorkingDirectory };
        var ordered = writable.OrderBy(static p => p, StringComparer.Ordinal).ToArray();
        foreach (var path in ordered)
        {
            sb.Append("  (subpath \"").Append(EscapeSeatbeltString(path)).Append("\")\n");
        }

        sb.Append(")\n");
        foreach (var path in ordered)
        {
            var gitPath = CombineNormalized(path, ".git");
            sb.Append("(deny file-write* (subpath \"").Append(EscapeSeatbeltString(gitPath)).Append("\"))\n");
        }
    }

    private static void AppendSeatbeltNetworkPolicy(StringBuilder sb, NetworkPolicy network)
    {
        if (network == NetworkPolicy.PublicInternetOnly)
        {
            sb.Append("(allow network-outbound (remote ip))\n");
            sb.Append("(deny network-outbound (remote ip \"localhost:*\"))\n");
            return;
        }

        sb.Append("(deny network*)\n");
    }

    private static string CombineNormalized(string basePath, string child)
        => basePath.TrimEnd('/', '\\') + "/" + child;

    private static string EscapeSeatbeltString(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
