using System.Runtime.InteropServices;
using System.Text;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;

namespace IntoChat.OS.Host.Boot;

public enum LidSleepOutcome
{
    NoAction = 0,
    DockedExternalMonitorContinued = 1,
    EnteredS2IdleFreezeAndLocked = 2,
    EphemeralZeroizedAndPoweredOff = 3,
}

public sealed partial class SuspendSecurityCoordinator
{
    public const int WdiosDisableCard = 0x0001;
    public const int WdiosEnableCard = 0x0002;
    private const ulong WdiocSetOptionsLinux = 0x80045704UL;
    private const ulong WdiocKeepAliveLinux = 0x80045705UL;

    private readonly SovereignBootMode _bootMode;
    private readonly bool _wipeOnLidCloseInEphemeral;
    private readonly EphemeralRamMasterKeyCustody? _ephemeralCustody;
    private readonly Func<CancellationToken, Task>? _lockOwnerSessionAsync;
    private readonly Action<bool>? _setExternalComputePaused;
    private readonly Func<CancellationToken, Task>? _flushCheckpointsAsync;
    private readonly Action? _ephemeralPowerOffAction;
    private readonly Action<int>? _watchdogOptionOverride;
    private readonly IPinnedSecretStore? _pinVault;
    private int _isSessionLocked;

    public SuspendSecurityCoordinator(
        SovereignBootMode bootMode = SovereignBootMode.Installed,
        bool wipeOnLidCloseInEphemeral = false,
        EphemeralRamMasterKeyCustody? ephemeralCustody = null,
        Func<CancellationToken, Task>? lockOwnerSessionAsync = null,
        Action<bool>? setExternalComputePaused = null,
        Func<CancellationToken, Task>? flushCheckpointsAsync = null,
        Action? ephemeralPowerOffAction = null,
        Action<int>? watchdogOptionOverride = null,
        IPinnedSecretStore? pinVault = null)
    {
        _bootMode = bootMode;
        _wipeOnLidCloseInEphemeral = wipeOnLidCloseInEphemeral;
        _ephemeralCustody = ephemeralCustody;
        _lockOwnerSessionAsync = lockOwnerSessionAsync;
        _setExternalComputePaused = setExternalComputePaused;
        _flushCheckpointsAsync = flushCheckpointsAsync;
        _ephemeralPowerOffAction = ephemeralPowerOffAction;
        _watchdogOptionOverride = watchdogOptionOverride;
        _pinVault = pinVault;
    }

    public bool IsSessionLocked => Volatile.Read(ref _isSessionLocked) != 0;

    public void UnlockSessionAfterHardwareVerification()
        => Interlocked.Exchange(ref _isSessionLocked, 0);

    public async Task<LidSleepOutcome> HandleLidStateChangedAsync(
        bool lidClosed,
        bool externalMonitorDocked,
        string sysPowerStatePath = "/sys/power/state",
        string watchdogDevicePath = "/dev/watchdog0",
        CancellationToken ct = default)
    {
        if (!lidClosed)
        {
            return LidSleepOutcome.NoAction;
        }

        if (_bootMode == SovereignBootMode.Ephemeral && _wipeOnLidCloseInEphemeral)
        {
            Interlocked.Exchange(ref _isSessionLocked, 1);
            _ephemeralCustody?.Zeroize();
            ZeroizeAllPinVaultBuffers();
            _ephemeralPowerOffAction?.Invoke();
            return LidSleepOutcome.EphemeralZeroizedAndPoweredOff;
        }

        if (externalMonitorDocked)
        {
            return LidSleepOutcome.DockedExternalMonitorContinued;
        }

        await EnterS2IdleFreezeAsync(sysPowerStatePath, watchdogDevicePath, ct).ConfigureAwait(false);
        return LidSleepOutcome.EnteredS2IdleFreezeAndLocked;
    }

    public async Task EnterS2IdleFreezeAsync(
        string sysPowerStatePath = "/sys/power/state",
        string watchdogDevicePath = "/dev/watchdog0",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sysPowerStatePath);
        await PrepareFreezeStateAsync(ct).ConfigureAwait(false);
        SetWatchdogOption(watchdogDevicePath, WdiosDisableCard);
        try
        {
            if (File.Exists(sysPowerStatePath))
            {
                await File.WriteAllBytesAsync(sysPowerStatePath, Encoding.ASCII.GetBytes("freeze\n"), ct).ConfigureAwait(false);
            }
        }
        finally
        {
            SetWatchdogOption(watchdogDevicePath, WdiosEnableCard);
            _setExternalComputePaused?.Invoke(false);
        }
    }

    private async Task PrepareFreezeStateAsync(CancellationToken ct)
    {
        Interlocked.Exchange(ref _isSessionLocked, 1);
        ZeroizeAllPinVaultBuffers();
        if (_lockOwnerSessionAsync is not null)
        {
            await _lockOwnerSessionAsync(ct).ConfigureAwait(false);
        }

        _setExternalComputePaused?.Invoke(true);
        if (_flushCheckpointsAsync is not null)
        {
            await _flushCheckpointsAsync(ct).ConfigureAwait(false);
        }
    }

    private void ZeroizeAllPinVaultBuffers()
    {
        _pinVault?.ZeroizeAll();
        PinVaultZeroizationRegistry.ZeroizeAllActive();
    }

    private unsafe void SetWatchdogOption(string watchdogDevicePath, int optionFlag)
    {
        if (_watchdogOptionOverride is not null)
        {
            _watchdogOptionOverride(optionFlag);
            return;
        }

        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(watchdogDevicePath) || !File.Exists(watchdogDevicePath))
        {
            return;
        }

        using var handle = File.OpenHandle(watchdogDevicePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var fd = (int)handle.DangerousGetHandle();
        var flag = optionFlag;
        _ = IoctlIntPtr(fd, WdiocSetOptionsLinux, &flag);
        if (optionFlag == WdiosEnableCard)
        {
            var dummy = 0;
            _ = IoctlIntPtr(fd, WdiocKeepAliveLinux, &dummy);
        }
    }

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static unsafe partial int IoctlIntPtr(int fd, ulong request, int* argp);
}
