namespace IntoChat.OS.Aspire.Hosting.Distribution;

/// <summary>
/// Enforces the Sovereign OS "No Shell / No Interpreter / No SUID Escape Surface" invariant (#961):
/// scans every file, symlink, and header in a staged rootfs directory and fails closed if any shell,
/// package manager, SSH server, compiler/debugger, <c>#!</c> shebang script, or SUID/SGID mode bit exists.
/// </summary>
public static class RootfsForbiddenBinaryScanner
{
    public static readonly IReadOnlySet<string> ForbiddenExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "dash", "ash", "zsh", "ksh", "csh", "tcsh", "fish", "busybox", "toybox",
        "sshd", "ssh", "scp", "sftp", "nc", "netcat", "ncat", "socat", "telnet", "curl", "wget",
        "apt", "apt-get", "dpkg", "dnf", "yum", "rpm", "apk", "pacman", "zypper", "flatpak", "snap",
        "python", "python3", "perl", "ruby", "node", "nodejs", "php", "lua", "awk", "gawk", "mawk",
        "gcc", "g++", "clang", "clang++", "ld", "as", "make", "cmake", "gdb", "lldb", "strace", "ltrace",
        "sudo", "su", "passwd", "chsh",
        "adbd", "adb", "zygote", "zygote64", "dalvikvm", "dalvikvm64", "dex2oat", "app_process", "app_process64", "pm", "am",
    };

    public static IReadOnlyList<string> ScanViolations(string rootfsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootfsDir);
        if (!Directory.Exists(rootfsDir))
        {
            throw new DirectoryNotFoundException($"Rootfs staging directory '{rootfsDir}' does not exist.");
        }

        var violations = new List<string>();
        var fullRoot = Path.GetFullPath(rootfsDir);
        Span<byte> magic = stackalloc byte[2];

        foreach (var entry in Directory.EnumerateFileSystemEntries(fullRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(fullRoot, entry).Replace('\\', '/');
            var name = Path.GetFileName(entry);
            var stem = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(name)
                : name;

            if (ForbiddenExecutables.Contains(name) || ForbiddenExecutables.Contains(stem))
            {
                violations.Add($"{rel}: forbidden binary or symlink '{name}'");
                continue;
            }

            var fsi = Directory.Exists(entry) ? (FileSystemInfo)new DirectoryInfo(entry) : new FileInfo(entry);
            if (fsi.LinkTarget is { Length: > 0 } target)
            {
                var targetName = Path.GetFileName(target.TrimEnd('/', '\\'));
                if (ForbiddenExecutables.Contains(targetName))
                {
                    violations.Add($"{rel}: symlink points to forbidden target '{target}'");
                }

                continue;
            }

            if (fsi is not FileInfo fi || !fi.Exists)
            {
                continue;
            }

            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(entry);
                if ((mode & (UnixFileMode.SetUser | UnixFileMode.SetGroup)) != 0)
                {
                    violations.Add($"{rel}: SUID/SGID bit set ({mode})");
                }
            }

            if (fi.Length >= 2)
            {
                using var fs = new FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Read(magic) == 2 && magic[0] == (byte)'#' && magic[1] == (byte)'!')
                {
                    violations.Add($"{rel}: interpreter shebang ('#!') script is forbidden in zero-shell EROFS");
                }
            }
        }

        return violations;
    }

    public static void AssertCleanOrThrow(string rootfsDir)
    {
        var violations = ScanViolations(rootfsDir);
        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                $"RootfsForbiddenBinaryScanner rejected Sovereign OS rootfs ({violations.Count} violation(s)):\n" +
                string.Join("\n", violations));
        }
    }
}
