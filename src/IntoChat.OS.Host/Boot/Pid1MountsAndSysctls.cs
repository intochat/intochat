using System.Runtime.InteropServices;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Host.Boot;

public interface IMountSyscall
{
    void EnsureDirectory(string path, int octalPermissions = 493); // 0755
    int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno);
}

public sealed record MountSpec(
    string Source,
    string Target,
    string FilesystemType,
    ulong MountFlags,
    string? Data = null,
    int DirectoryOctalPermissions = 493);

/// <summary>
/// Early <c>PID 1</c> virtual filesystem mounter and one-way Linux kernel lockdown sysctl hardener (#941).
/// Uses AOT-safe <see cref="LibraryImportAttribute"/> against <c>libc</c> with zero <c>/bin/sh</c> or <c>mount(8)</c> dependencies.
/// </summary>
public static partial class Pid1MountsAndSysctls
{
    public const ulong MsRdOnly = 1UL;
    public const ulong MsNoSuid = 2UL;
    public const ulong MsNoDev = 4UL;
    public const ulong MsNoExec = 8UL;
    public const ulong MsSynchronous = 16UL;
    public const ulong MsRemount = 32UL;
    public const ulong MsStrictAtime = 1UL << 24;

    public const int ErrnoBusy = 16;   // EBUSY
    public const int ErrnoInval = 22;  // EINVAL
    public const int ErrnoNoEnt = 2;   // ENOENT

    public static readonly IReadOnlyList<MountSpec> EarlyVirtualMounts =
    [
        new("proc", "/proc", "proc", MsNoSuid | MsNoDev | MsNoExec, "hidepid=2,gid=0"),
        new("sysfs", "/sys", "sysfs", MsNoSuid | MsNoDev | MsNoExec),
        new("devtmpfs", "/dev", "devtmpfs", MsNoSuid, "mode=0755"),
        new("devpts", "/dev/pts", "devpts", MsNoSuid | MsNoExec, "gid=5,mode=0620,ptmxmode=0666"),
        new("tmpfs", "/dev/shm", "tmpfs", MsNoSuid | MsNoDev | MsNoExec, "mode=1777,size=256m", 511), // 0777 sticky
        new("tmpfs", "/run", "tmpfs", MsNoSuid | MsNoDev | MsNoExec, "mode=0755,size=128m"),
        new("tmpfs", "/tmp", "tmpfs", MsNoSuid | MsNoDev | MsNoExec, "mode=1777,size=512m", 511),
        new("cgroup2", "/sys/fs/cgroup", "cgroup2", MsNoSuid | MsNoDev | MsNoExec, "nsdelegate,memory_recursiveprot"),
    ];

    public static readonly IReadOnlyList<(string RelativeSysctlPath, string Value, bool Required)> LockdownSysctls =
    [
        ("kernel/kptr_restrict", "2", true),
        ("kernel/dmesg_restrict", "1", true),
        ("kernel/unprivileged_bpf_disabled", "1", true),
        ("kernel/yama/ptrace_scope", "3", true),
        ("kernel/kexec_load_disabled", "1", false),
        ("kernel/perf_event_paranoid", "3", false),
        ("kernel/core_pattern", "|/bin/false", true),
        ("fs/protected_symlinks", "1", true),
        ("fs/protected_hardlinks", "1", true),
        ("fs/protected_fifos", "2", false),
        ("fs/protected_regular", "2", false),
        ("fs/suid_dumpable", "0", true),
        ("net/ipv4/conf/all/forwarding", "0", true),
        ("net/ipv4/conf/all/accept_redirects", "0", false),
        ("net/ipv4/conf/all/send_redirects", "0", false),
        ("net/ipv4/tcp_timestamps", "0", false),
        ("net/ipv6/conf/all/forwarding", "0", false),
        ("net/ipv6/conf/all/accept_redirects", "0", false),
    ];

    public static void MountEarlyFilesystems(IMountSyscall? syscall = null)
    {
        var effective = syscall ?? LinuxLibcMountSyscall.Instance;

        foreach (var spec in EarlyVirtualMounts)
        {
            effective.EnsureDirectory(spec.Target, spec.DirectoryOctalPermissions);
            var rc = effective.Mount(spec.Source, spec.Target, spec.FilesystemType, spec.MountFlags, spec.Data, out var errno);
            if (rc == 0)
            {
                continue;
            }

            if (errno == ErrnoBusy)
            {
                // Already mounted by initramfs: enforce hardened flags (MS_NOEXEC / hidepid=2) via MS_REMOUNT.
                var remountRc = effective.Mount(
                    spec.Source,
                    spec.Target,
                    spec.FilesystemType,
                    spec.MountFlags | MsRemount,
                    spec.Data,
                    out var remountErrno);
                if (remountRc != 0 && remountErrno != ErrnoInval)
                {
                    throw new InvalidOperationException(
                        $"PID 1 failed to remount '{spec.Target}' ({spec.FilesystemType}) with lockdown flags (errno={remountErrno}).");
                }

                continue;
            }

            throw new InvalidOperationException(
                $"PID 1 failed to mount early virtual filesystem '{spec.Target}' ({spec.FilesystemType}, errno={errno}).");
        }

        effective.EnsureDirectory("/run/intochat", 488); // 0750
        effective.EnsureDirectory("/run/intochat/shell", 488);
    }

    public static int ApplyKernelLockdownSysctls(string procSysRoot = "/proc/sys")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(procSysRoot);
        var normalizedRoot = Path.GetFullPath(procSysRoot);
        var applied = 0;

        foreach (var (relPath, value, required) in LockdownSysctls)
        {
            var fullPath = PathConfinement.ResolveUnder(normalizedRoot, relPath, refuseLinks: true);

            if (!File.Exists(fullPath))
            {
                if (required && Directory.Exists(Path.GetDirectoryName(fullPath)))
                {
                    // Create in synthetic test trees when parent exists, or fail if real /proc/sys misses a required node
                    if (!normalizedRoot.Replace('\\', '/').Equals("/proc/sys", StringComparison.Ordinal))
                    {
                        File.WriteAllText(fullPath, value + "\n");
                        applied++;
                        continue;
                    }

                    throw new InvalidOperationException($"Required Linux kernel lockdown sysctl '{fullPath}' is missing.");
                }

                continue;
            }

            File.WriteAllText(fullPath, value + "\n");
            applied++;
        }

        return applied;
    }

    public sealed partial class LinuxLibcMountSyscall : IMountSyscall
    {
        public static LinuxLibcMountSyscall Instance { get; } = new();

        public void EnsureDirectory(string path, int octalPermissions = 493)
        {
            Directory.CreateDirectory(path);
            if (OperatingSystem.IsLinux())
            {
                _ = Chmod(path, (uint)octalPermissions);
            }
        }

        public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
        {
            if (!OperatingSystem.IsLinux())
            {
                errno = 0;
                return 0;
            }

            var rc = LibcMount(source, target, filesystemType, (nuint)mountFlags, data);
            errno = rc == 0 ? 0 : Marshal.GetLastPInvokeError();
            return rc;
        }

        [LibraryImport("libc", EntryPoint = "mount", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        private static partial int LibcMount(string source, string target, string filesystemtype, nuint mountflags, string? data);

        [LibraryImport("libc", EntryPoint = "chmod", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        private static partial int Chmod(string pathname, uint mode);
    }
}
