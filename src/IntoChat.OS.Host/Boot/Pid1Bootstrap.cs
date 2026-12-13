using IntoChat.OS.Host.Networking;

namespace IntoChat.OS.Host.Boot;

/// <summary>
/// Coordinated <c>PID 1</c> bootstrap container created in <c>Program.cs</c> when <c>--pid1</c> is active (#813, #814, #815).
/// </summary>
public sealed class Pid1Bootstrap : IAsyncDisposable
{
    public KernelCmdline Cmdline { get; }
    public Pid1SignalAndShutdownSupervisor SignalSupervisor { get; }
    public HardwareWatchdogAndBootCommitter WatchdogAndCommitter { get; }
    public SovereignRingJournal RingJournal { get; }

    private Pid1Bootstrap(
        KernelCmdline cmdline,
        Pid1SignalAndShutdownSupervisor signalSupervisor,
        HardwareWatchdogAndBootCommitter watchdogAndCommitter,
        SovereignRingJournal ringJournal)
    {
        Cmdline = cmdline;
        SignalSupervisor = signalSupervisor;
        WatchdogAndCommitter = watchdogAndCommitter;
        RingJournal = ringJournal;
    }

    public static Pid1Bootstrap? TryInitializeForArgs(
        string[] args,
        string? rawProcCmdlineOverride = null,
        IMountSyscall? mountSyscall = null,
        INftablesLoader? firewallLoader = null,
        IWatchdogDevice? watchdogDevice = null,
        IPid1SystemCalls? pid1Syscalls = null,
        string procSysRoot = "/proc/sys",
        string espBootRoot = "/boot",
        int wireGuardUdpPort = 51820,
        string encryptedLogRoot = "/var/lib/intochat/logs")
    {
        ArgumentNullException.ThrowIfNull(args);
        var hasPid1Arg = false;
        foreach (var arg in args)
        {
            if (string.Equals(arg?.Trim(), KernelCmdlineParser.Pid1Flag, StringComparison.Ordinal))
            {
                hasPid1Arg = true;
                break;
            }
        }

        if (!hasPid1Arg)
        {
            return null;
        }

        // 1. Mount early virtual filesystems (/proc hidepid=2, /sys, /dev, /dev/shm noexec, /run noexec, cgroup2)
        Pid1MountsAndSysctls.MountEarlyFilesystems(mountSyscall);

        // 2. Read /proc/cmdline and enforce one-way kernel lockdown sysctls
        var rawCmdline = rawProcCmdlineOverride
            ?? (File.Exists("/proc/cmdline") ? File.ReadAllText("/proc/cmdline") : "intochat.mode=ephemeral intochat.slot=a");
        var cmdline = KernelCmdlineParser.Parse(rawCmdline, args);
        _ = Pid1MountsAndSysctls.ApplyKernelLockdownSysctls(procSysRoot);

        // 3. Load default-DROP nftables host firewall BEFORE any NIC transitions to IFF_UP
        var fwLoader = firewallLoader ?? LinuxNftablesProcessLoader.Instance;
        SovereignFirewallPolicy.ApplyAtomicRuleset(
            new FirewallParameters(WireGuardUdpListenPort: wireGuardUdpPort),
            fwLoader);

        // 4. Open /dev/watchdog0 (30s timeout) and stage A/B boot committer
        var activeSlot = string.IsNullOrWhiteSpace(cmdline.ActiveSlot) ? "a" : cmdline.ActiveSlot;
        var watchdog = new HardwareWatchdogAndBootCommitter(
            activeSlot: activeSlot,
            espBootRoot: espBootRoot,
            watchdog: watchdogDevice,
            mountSyscall: mountSyscall);

        // 5. Create bounded secret-redacted ring journal & orphan-only SIGCHLD/SIGPWR supervisor
        var logDir = cmdline.Mode is SovereignBootMode.Installed or SovereignBootMode.Portable
            ? encryptedLogRoot
            : null;
        var journal = new SovereignRingJournal(cmdline.Mode, encryptedLogDirectory: logDir);
        var signals = new Pid1SignalAndShutdownSupervisor(pid1Syscalls);

        return new Pid1Bootstrap(cmdline, signals, watchdog, journal);
    }

    public async ValueTask DisposeAsync()
    {
        SignalSupervisor.Dispose();
        await WatchdogAndCommitter.DisposeAsync().ConfigureAwait(false);
        RingJournal.Dispose();
    }

    private sealed class LinuxNftablesProcessLoader : INftablesLoader
    {
        public static LinuxNftablesProcessLoader Instance { get; } = new();

        public void LoadAtomicRuleset(string rulesetText)
        {
            if (!OperatingSystem.IsLinux())
            {
                return;
            }

            var nftPath = File.Exists("/usr/sbin/nft") ? "/usr/sbin/nft" : "/sbin/nft";
            if (!File.Exists(nftPath))
            {
                return;
            }

            var psi = new System.Diagnostics.ProcessStartInfo(nftPath)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("-");

            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null)
            {
                return;
            }

            proc.StandardInput.Write(rulesetText);
            proc.StandardInput.Close();
            proc.WaitForExit(5_000);
            if (proc.ExitCode != 0)
            {
                var err = proc.StandardError.ReadToEnd();
                throw new InvalidOperationException($"PID 1 failed to load atomic nftables ruleset: {err}");
            }
        }
    }
}
