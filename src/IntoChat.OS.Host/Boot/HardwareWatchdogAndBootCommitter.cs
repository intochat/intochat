using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Host.Boot;

public sealed record BootHealthChecklist(
    bool OrleansSiloReady,
    bool CustodyValidated,
    bool GpuProbeCompleted,
    bool DrmShellFirstFrameCommitted)
{
    public bool AllHealthy =>
        OrleansSiloReady &&
        CustodyValidated &&
        GpuProbeCompleted &&
        DrmShellFirstFrameCommitted;
}

public interface IWatchdogDevice : IDisposable
{
    bool IsOpen { get; }
    int TimeoutSeconds { get; }
    int KeepAliveCount { get; }
    bool MagicCloseWritten { get; }
    void OpenAndConfigure(int timeoutSeconds);
    void PulseKeepAlive();
    void DisarmGracefully();
}

/// <summary>
/// Hardware watchdog (<c>/dev/watchdog0</c>, 30s timeout) and <c>systemd-boot</c> Automatic Boot Assessment
/// atomic A/B slot committer (<c>intochat-{slot}+&lt;left&gt;-&lt;tried&gt;.efi</c> -&gt; <c>intochat-{slot}.efi</c>) (#944).
/// <para>
/// Never commits the active boot slot until <see cref="BootHealthChecklist.AllHealthy"/> is <c>true</c>
/// (including <c>DrmShellFirstFrameCommitted</c>). Momentarily remounts <c>/boot</c> (ESP) read-write with
/// <c>MS_NOEXEC | MS_NOSUID | MS_NODEV</c> for the atomic rename and immediately remounts <c>/boot</c>
/// <c>MS_RDONLY</c> in <c>finally</c>.
/// </para>
/// </summary>
public sealed partial class HardwareWatchdogAndBootCommitter : IAsyncDisposable
{
    public const int DefaultTimeoutSeconds = 30;
    private readonly IWatchdogDevice _watchdog;
    private readonly IMountSyscall _mountSyscall;
    private readonly string _espBootRoot;
    private readonly string _activeSlot;
    private readonly Lock _gate = new();
    private BootHealthChecklist _health = new(false, false, false, false);
    private bool _slotCommitted;
    private bool _disposed;

    [GeneratedRegex(@"^intochat-([ab])\+(\d+)(?:-(\d+))?\.efi$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AssessmentEfiPattern();

    public HardwareWatchdogAndBootCommitter(
        string activeSlot,
        string espBootRoot = "/boot",
        IWatchdogDevice? watchdog = null,
        IMountSyscall? mountSyscall = null,
        int timeoutSeconds = DefaultTimeoutSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activeSlot);
        var normalizedSlot = activeSlot.Trim().ToLowerInvariant();
        if (normalizedSlot is not ("a" or "b"))
        {
            throw new ArgumentException($"Active slot must be 'a' or 'b', got '{activeSlot}'.", nameof(activeSlot));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(espBootRoot);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutSeconds, 5);

        _activeSlot = normalizedSlot;
        _espBootRoot = espBootRoot;
        _watchdog = watchdog ?? new LinuxDevWatchdog0();
        _mountSyscall = mountSyscall ?? Pid1MountsAndSysctls.LinuxLibcMountSyscall.Instance;
        _watchdog.OpenAndConfigure(timeoutSeconds);
    }

    public BootHealthChecklist CurrentHealth
    {
        get
        {
            lock (_gate)
            {
                return _health;
            }
        }
    }

    public bool IsSlotCommitted
    {
        get
        {
            lock (_gate)
            {
                return _slotCommitted;
            }
        }
    }

    public bool UpdateHealthAndTryCommit(Func<BootHealthChecklist, BootHealthChecklist> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);
        bool shouldCommit;
        lock (_gate)
        {
            _health = updater(_health);
            shouldCommit = _health.AllHealthy && !_slotCommitted;
        }

        if (_health.AllHealthy)
        {
            _watchdog.PulseKeepAlive();
        }

        if (!shouldCommit)
        {
            return false;
        }

        CommitActiveBootSlotOnEsp();
        lock (_gate)
        {
            _slotCommitted = true;
        }

        return true;
    }

    /// <summary>
    /// Parses a <c>READY=1\nFIRST_FRAME_NS=&lt;ts&gt;</c> readiness payload from <c>intochat_drm_shell</c> (#928 / #944).
    /// </summary>
    public bool TryNotifyDrmReadinessDatagram(string datagram)
    {
        if (string.IsNullOrWhiteSpace(datagram))
        {
            return false;
        }

        var hasReady = false;
        var hasFirstFrame = false;
        foreach (var rawLine in datagram.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.Equals("READY=1", StringComparison.Ordinal))
            {
                hasReady = true;
            }
            else if (rawLine.StartsWith("FIRST_FRAME_NS=", StringComparison.Ordinal)
                && long.TryParse(rawLine["FIRST_FRAME_NS=".Length..], out var ns)
                && ns > 0)
            {
                hasFirstFrame = true;
            }
        }

        if (!hasReady || !hasFirstFrame)
        {
            return false;
        }

        return UpdateHealthAndTryCommit(static h => h with { DrmShellFirstFrameCommitted = true });
    }

    public void PulseIfHealthy()
    {
        BootHealthChecklist snap;
        lock (_gate)
        {
            snap = _health;
        }

        if (snap.AllHealthy)
        {
            _watchdog.PulseKeepAlive();
        }
    }

    /// <summary>
    /// Writes magic <c>'V'</c> (<c>WDIOS_DISABLECARD</c>) only on intentional clean shutdown so
    /// <c>RB_POWER_OFF</c> does not reset a powered-off laptop; fatal crashes skip this so hardware resets in 30s!
    /// </summary>
    public void DisarmForIntentionalShutdown() => _watchdog.DisarmGracefully();

    private void CommitActiveBootSlotOnEsp()
    {
        var linuxEfiDir = Path.Combine(_espBootRoot, "EFI", "Linux");
        if (!Directory.Exists(linuxEfiDir))
        {
            return;
        }

        var pendingFiles = Directory.GetFiles(linuxEfiDir, $"intochat-{_activeSlot}+*.efi");
        if (pendingFiles.Length == 0)
        {
            return;
        }

        const ulong rwLockdownFlags =
            Pid1MountsAndSysctls.MsRemount |
            Pid1MountsAndSysctls.MsNoExec |
            Pid1MountsAndSysctls.MsNoSuid |
            Pid1MountsAndSysctls.MsNoDev;

        var rc = _mountSyscall.Mount("none", _espBootRoot, string.Empty, rwLockdownFlags, null, out var errno);
        if (rc != 0)
        {
            throw new InvalidOperationException($"Failed to remount ESP '{_espBootRoot}' read-write for A/B commit (errno={errno}).");
        }

        try
        {
            var committedPath = Path.Combine(linuxEfiDir, $"intochat-{_activeSlot}.efi");
            foreach (var file in pendingFiles)
            {
                var fileName = Path.GetFileName(file);
                if (!AssessmentEfiPattern().IsMatch(fileName))
                {
                    continue;
                }

                File.Move(file, committedPath, overwrite: true);
                using var fs = new FileStream(committedPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                fs.Flush(flushToDisk: true);
            }
        }
        finally
        {
            const ulong roLockdownFlags =
                Pid1MountsAndSysctls.MsRemount |
                Pid1MountsAndSysctls.MsRdOnly |
                Pid1MountsAndSysctls.MsNoExec |
                Pid1MountsAndSysctls.MsNoSuid |
                Pid1MountsAndSysctls.MsNoDev;
            _ = _mountSyscall.Mount("none", _espBootRoot, string.Empty, roLockdownFlags, null, out _);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            _watchdog.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    public sealed partial class LinuxDevWatchdog0(string devicePath = "/dev/watchdog0") : IWatchdogDevice
    {
        // Linux <linux/watchdog.h> ioctl constants on x86_64/arm64:
        private const nuint WdiocKeepAlive = 0x80045705;
        private const nuint WdiocSetTimeout = 0xC0045706;
        private const nuint WdiocSetOptions = 0x80045704;
        private const int WdiosDisableCard = 0x0001;

        private int _fd = -1;
        private int _keepAliveCount;

        public bool IsOpen => _fd >= 0;
        public int TimeoutSeconds { get; private set; }
        public int KeepAliveCount => Volatile.Read(ref _keepAliveCount);
        public bool MagicCloseWritten { get; private set; }

        public void OpenAndConfigure(int timeoutSeconds)
        {
            TimeoutSeconds = timeoutSeconds;
            if (!OperatingSystem.IsLinux() || !File.Exists(devicePath))
            {
                return;
            }

            const int oWrOnly = 1;
            const int oCloExec = 0x80000;
            _fd = LibcOpen(devicePath, oWrOnly | oCloExec);
            if (_fd < 0)
            {
                return;
            }

            var requested = timeoutSeconds;
            _ = LibcIoctlInt(_fd, WdiocSetTimeout, ref requested);
            TimeoutSeconds = requested;
            PulseKeepAlive();
        }

        public void PulseKeepAlive()
        {
            Interlocked.Increment(ref _keepAliveCount);
            if (_fd >= 0 && OperatingSystem.IsLinux())
            {
                var dummy = 0;
                _ = LibcIoctlInt(_fd, WdiocKeepAlive, ref dummy);
            }
        }

        public void DisarmGracefully()
        {
            MagicCloseWritten = true;
            if (_fd < 0 || !OperatingSystem.IsLinux())
            {
                return;
            }

            var disable = WdiosDisableCard;
            _ = LibcIoctlInt(_fd, WdiocSetOptions, ref disable);
            unsafe
            {
                byte magicV = (byte)'V';
                _ = LibcWrite(_fd, &magicV, 1);
            }

            _ = LibcClose(_fd);
            _fd = -1;
        }

        public void Dispose()
        {
            if (_fd >= 0 && OperatingSystem.IsLinux())
            {
                _ = LibcClose(_fd);
                _fd = -1;
            }
        }

        [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        private static partial int LibcOpen(string pathname, int flags);

        [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
        private static partial int LibcIoctlInt(int fd, nuint request, ref int arg);

        [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
        private static unsafe partial nint LibcWrite(int fd, byte* buf, nuint count);

        [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
        private static partial int LibcClose(int fd);
    }
}
