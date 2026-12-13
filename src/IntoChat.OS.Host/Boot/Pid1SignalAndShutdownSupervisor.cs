using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace IntoChat.OS.Host.Boot;

public enum Pid1ExitIntent
{
    PowerOff = 0,
    Reboot = 1,
    RebootIntoUpdatedSlot = 2,
}

public interface IPid1SystemCalls
{
    int CurrentPid { get; }
    int SetChildSubreaper();
    IReadOnlyList<int> ListChildPids(int parentPid);
    bool TryWaitSpecificPidNoHang(int pid, out int exitStatus);
    void SyncFilesystems();
    int RemountReadOnly(string mountPoint);
    int RebootSystem(Pid1ExitIntent intent);
}

/// <summary>
/// <c>PID 1</c> orphan-only zombie reaper (<c>SIGCHLD</c>), ACPI <c>SIGPWR</c>/<c>SIGTERM</c> drain coordinator,
/// read-only state volume finalizer, and <c>reboot(2)</c> lifecycle supervisor (#942).
/// <para>
/// Critical .NET compatibility rule: <c>System.Diagnostics.Process</c> tracks direct child PIDs via its own
/// wait loop. Reaping <c>waitpid(-1, WNOHANG)</c> indiscriminately would steal exit codes from active
/// <c>HostProcess</c> and <c>ConfinedProcessSession</c> instances. Therefore, <see cref="ReapUntrackedOrphans"/>
/// enumerates reparented child PIDs and calls <c>waitpid(pid, &amp;status, WNOHANG)</c> ONLY for PIDs not
/// registered in <see cref="TrackManagedChildPid"/>!
/// </para>
/// </summary>
public sealed partial class Pid1SignalAndShutdownSupervisor : IDisposable
{
    public const int LinuxRebootCmdRestart = 0x01234567;
    public const uint LinuxRebootCmdPowerOff = 0x4321FEDC;
    public const int PrSetChildSubreaper = 36;
    public const int WaitNoHang = 1; // WNOHANG
    public const int SigChld = 17;
    public const int SigPwr = 30;

    private readonly IPid1SystemCalls _syscalls;
    private readonly ConcurrentDictionary<int, byte> _managedDirectPids = new();
    private readonly List<Func<CancellationToken, Task>> _flushCallbacks = [];
    private readonly Lock _gate = new();
    private readonly List<PosixSignalRegistration> _signalRegistrations = [];
    private Pid1ExitIntent _exitIntent = Pid1ExitIntent.PowerOff;
    private int _finalized;
    private int _reapedCount;
    private bool _disposed;

    public Pid1SignalAndShutdownSupervisor(IPid1SystemCalls? syscalls = null)
    {
        _syscalls = syscalls ?? LinuxPid1SystemCalls.Instance;
    }

    public Pid1ExitIntent ExitIntent
    {
        get
        {
            lock (_gate)
            {
                return _exitIntent;
            }
        }
    }

    public int ReapedOrphanCount => Volatile.Read(ref _reapedCount);

    public bool IsFinalized => Volatile.Read(ref _finalized) != 0;

    public void RequestExitIntent(Pid1ExitIntent intent)
    {
        lock (_gate)
        {
            _exitIntent = intent;
        }
    }

    public IDisposable TrackManagedChildPid(int pid)
    {
        if (pid <= 0)
        {
            return EmptyLease.Instance;
        }

        _managedDirectPids[pid] = 1;
        return new ManagedPidLease(_managedDirectPids, pid);
    }

    public void RegisterPreUnmountFlush(Func<CancellationToken, Task> flushCallback)
    {
        ArgumentNullException.ThrowIfNull(flushCallback);
        lock (_gate)
        {
            _flushCallbacks.Add(flushCallback);
        }
    }

    public void ArmPosixSignals(Action onGracefulShutdownRequested)
    {
        ArgumentNullException.ThrowIfNull(onGracefulShutdownRequested);
        _ = _syscalls.SetChildSubreaper();

        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        _signalRegistrations.Add(PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
        {
            ctx.Cancel = true;
            onGracefulShutdownRequested();
        }));

        _signalRegistrations.Add(PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
        {
            ctx.Cancel = true;
            onGracefulShutdownRequested();
        }));

        if (OperatingSystem.IsLinux())
        {
            _signalRegistrations.Add(PosixSignalRegistration.Create((PosixSignal)SigChld, ctx =>
            {
                ctx.Cancel = true;
                _ = ReapUntrackedOrphans();
            }));

            _signalRegistrations.Add(PosixSignalRegistration.Create((PosixSignal)SigPwr, ctx =>
            {
                ctx.Cancel = true;
                RequestExitIntent(Pid1ExitIntent.PowerOff);
                onGracefulShutdownRequested();
            }));
        }
    }

    /// <summary>
    /// Reaps only reparented orphan processes not tracked by <see cref="TrackManagedChildPid"/>,
    /// preserving race-free exit-code capture for <c>System.Diagnostics.Process</c>.
    /// </summary>
    public int ReapUntrackedOrphans()
    {
        var reapedThisPass = 0;
        var children = _syscalls.ListChildPids(_syscalls.CurrentPid);

        foreach (var childPid in children)
        {
            if (childPid <= 1 || _managedDirectPids.ContainsKey(childPid))
            {
                continue;
            }

            if (_syscalls.TryWaitSpecificPidNoHang(childPid, out _))
            {
                reapedThisPass++;
                Interlocked.Increment(ref _reapedCount);
            }
        }

        return reapedThisPass;
    }

    /// <summary>
    /// Executes the deterministic bare-metal persistence &amp; power-down sequence:
    /// 1. Flushes registered durable stores (<c>RelateGraphs</c> / <c>BrainLog</c>).
    /// 2. Calls <c>sync()</c> and remounts <paramref name="stateMountPoint"/> (<c>/var/lib/intochat</c>) read-only (<c>MS_RDONLY</c>).
    /// 3. Calls <c>sync()</c> again and invokes <c>reboot(RB_POWER_OFF)</c> or <c>reboot(RB_AUTOBOOT)</c> when running as <c>PID 1</c>.
    /// </summary>
    public async Task ExecuteFinalShutdownAsync(
        string stateMountPoint = "/var/lib/intochat",
        bool invokeKernelRebootSyscall = true,
        CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _finalized, 1) != 0)
        {
            return;
        }

        Func<CancellationToken, Task>[] callbacks;
        Pid1ExitIntent intent;
        lock (_gate)
        {
            callbacks = [.. _flushCallbacks];
            intent = _exitIntent;
        }

        foreach (var cb in callbacks)
        {
            await cb(ct).ConfigureAwait(false);
        }

        _ = ReapUntrackedOrphans();
        _syscalls.SyncFilesystems();

        if (!string.IsNullOrWhiteSpace(stateMountPoint))
        {
            _ = _syscalls.RemountReadOnly(stateMountPoint);
        }

        _syscalls.SyncFilesystems();

        if (invokeKernelRebootSyscall)
        {
            _ = _syscalls.RebootSystem(intent);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var reg in _signalRegistrations)
        {
            reg.Dispose();
        }

        _signalRegistrations.Clear();
    }

    private sealed class ManagedPidLease(ConcurrentDictionary<int, byte> map, int pid) : IDisposable
    {
        public void Dispose() => map.TryRemove(pid, out _);
    }

    private sealed class EmptyLease : IDisposable
    {
        public static EmptyLease Instance { get; } = new();
        public void Dispose() { }
    }

    public sealed partial class LinuxPid1SystemCalls : IPid1SystemCalls
    {
        public static LinuxPid1SystemCalls Instance { get; } = new();

        public int CurrentPid => Environment.ProcessId;

        public int SetChildSubreaper()
        {
            if (!OperatingSystem.IsLinux())
            {
                return 0;
            }

            return Prctl(PrSetChildSubreaper, 1, 0, 0, 0);
        }

        public IReadOnlyList<int> ListChildPids(int parentPid)
        {
            if (!OperatingSystem.IsLinux())
            {
                return [];
            }

            var results = new List<int>();
            var childrenPath = $"/proc/{parentPid}/task/{parentPid}/children";
            if (File.Exists(childrenPath))
            {
                var raw = File.ReadAllText(childrenPath);
                foreach (var token in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (int.TryParse(token, out var pid) && pid > 1)
                    {
                        results.Add(pid);
                    }
                }

                return results;
            }

            // Fallback scan over /proc/<pid>/stat for Zombie ('Z') children whose PPID == parentPid
            if (!Directory.Exists("/proc"))
            {
                return results;
            }

            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                var name = Path.GetFileName(dir);
                if (!int.TryParse(name, out var pid) || pid <= 1)
                {
                    continue;
                }

                var statPath = Path.Combine(dir, "stat");
                if (!File.Exists(statPath))
                {
                    continue;
                }

                try
                {
                    var stat = File.ReadAllText(statPath);
                    var closeParen = stat.LastIndexOf(')');
                    if (closeParen < 0 || closeParen + 2 >= stat.Length)
                    {
                        continue;
                    }

                    var fields = stat[(closeParen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length >= 2
                        && fields[0] == "Z"
                        && int.TryParse(fields[1], out var ppid)
                        && ppid == parentPid)
                    {
                        results.Add(pid);
                    }
                }
                catch (IOException)
                {
                    // Process exited during scan.
                }
            }

            return results;
        }

        public bool TryWaitSpecificPidNoHang(int pid, out int exitStatus)
        {
            exitStatus = 0;
            if (!OperatingSystem.IsLinux() || pid <= 1)
            {
                return false;
            }

            var waited = WaitPid(pid, out exitStatus, WaitNoHang);
            return waited == pid;
        }

        public void SyncFilesystems()
        {
            if (OperatingSystem.IsLinux())
            {
                Sync();
            }
        }

        public int RemountReadOnly(string mountPoint)
        {
            if (!OperatingSystem.IsLinux() || !Directory.Exists(mountPoint))
            {
                return 0;
            }

            return Pid1MountsAndSysctls.LinuxLibcMountSyscall.Instance.Mount(
                "none",
                mountPoint,
                string.Empty,
                Pid1MountsAndSysctls.MsRemount | Pid1MountsAndSysctls.MsRdOnly,
                null,
                out _);
        }

        public int RebootSystem(Pid1ExitIntent intent)
        {
            if (!OperatingSystem.IsLinux() || CurrentPid != 1)
            {
                return 0;
            }

            var cmd = intent == Pid1ExitIntent.PowerOff
                ? unchecked((int)LinuxRebootCmdPowerOff)
                : LinuxRebootCmdRestart;
            return Reboot(cmd);
        }

        [LibraryImport("libc", EntryPoint = "waitpid", SetLastError = true)]
        private static partial int WaitPid(int pid, out int status, int options);

        [LibraryImport("libc", EntryPoint = "prctl", SetLastError = true)]
        private static partial int Prctl(int option, nuint arg2, nuint arg3, nuint arg4, nuint arg5);

        [LibraryImport("libc", EntryPoint = "sync")]
        private static partial void Sync();

        [LibraryImport("libc", EntryPoint = "reboot", SetLastError = true)]
        private static partial int Reboot(int cmd);
    }
}
