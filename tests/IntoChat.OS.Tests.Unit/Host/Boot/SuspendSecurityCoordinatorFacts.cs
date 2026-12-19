using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.Ephemeral;

namespace IntoChat.OS.Tests.Unit.Host.Boot;

/// <summary>
/// Unit verification for <see cref="SuspendSecurityCoordinator"/> (#926):
/// <list type="number">
/// <item>Locks Owner UI session, pauses external GPU compute, flushes RelateDB checkpoints, and brackets <c>freeze</c> (<c>s2idle</c>) atomically with <c>WDIOS_DISABLECARD</c> / <c>WDIOS_ENABLECARD</c> (never writing <c>disk</c> S4 hibernation).</item>
/// <item>Remains locked on wake until explicit hardware FIDO2 / PIN verification unlocks the session.</item>
/// <item>Continues seamlessly when docked to an external DP/HDMI monitor, and triggers instant RAM zeroize + power-off on lid close in <see cref="SovereignBootMode.Ephemeral"/> mode when armed.</item>
/// </list>
/// </summary>
public sealed class SuspendSecurityCoordinatorFacts
{
    [Fact]
    public async Task LidCloseUndockedLocksSessionBracketsWatchdogAroundS2IdleFreezeAndRemainsLockedOnWake()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-s2idle-test-").FullName;
        try
        {
            var sysPowerPath = Path.Combine(tempDir, "state");
            await File.WriteAllTextAsync(sysPowerPath, string.Empty, ct);

            var events = new List<string>();
            var coordinator = new SuspendSecurityCoordinator(
                bootMode: SovereignBootMode.Installed,
                lockOwnerSessionAsync: _ =>
                {
                    events.Add("lock-ui");
                    return Task.CompletedTask;
                },
                setExternalComputePaused: paused => events.Add(paused ? "pause-gpu" : "resume-gpu"),
                flushCheckpointsAsync: _ =>
                {
                    events.Add("flush-relate");
                    return Task.CompletedTask;
                },
                watchdogOptionOverride: opt =>
                    events.Add(opt == SuspendSecurityCoordinator.WdiosDisableCard ? "wdt-disable" : "wdt-enable"));

            var outcome = await coordinator.HandleLidStateChangedAsync(
                lidClosed: true,
                externalMonitorDocked: false,
                sysPowerStatePath: sysPowerPath,
                ct: ct);

            Assert.Equal(LidSleepOutcome.EnteredS2IdleFreezeAndLocked, outcome);
            Assert.True(coordinator.IsSessionLocked);

            var writtenPowerState = (await File.ReadAllTextAsync(sysPowerPath, ct)).Trim();
            Assert.Equal("freeze", writtenPowerState);
            Assert.DoesNotContain("disk", writtenPowerState, StringComparison.OrdinalIgnoreCase);

            // Verify exact atomic sequence: lock -> pause GPU -> flush Relate -> disable watchdog -> [freeze] -> enable watchdog -> resume GPU
            Assert.Equal(
                ["lock-ui", "pause-gpu", "flush-relate", "wdt-disable", "wdt-enable", "resume-gpu"],
                events);

            // Docked external monitor continues without s2idle sleep
            var dockedOutcome = await coordinator.HandleLidStateChangedAsync(
                lidClosed: true,
                externalMonitorDocked: true,
                sysPowerStatePath: sysPowerPath,
                ct: ct);
            Assert.Equal(LidSleepOutcome.DockedExternalMonitorContinued, dockedOutcome);

            coordinator.UnlockSessionAfterHardwareVerification();
            Assert.False(coordinator.IsSessionLocked);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task EphemeralModeWithArmedLidWipeZeroizesRamMasterKeyAndPowersOffImmediately()
    {
        var ct = TestContext.Current.CancellationToken;
        using var ephemeralCustody = new EphemeralRamMasterKeyCustody();
        var poweredOff = false;

        var coordinator = new SuspendSecurityCoordinator(
            bootMode: SovereignBootMode.Ephemeral,
            wipeOnLidCloseInEphemeral: true,
            ephemeralCustody: ephemeralCustody,
            ephemeralPowerOffAction: () => poweredOff = true);

        var outcome = await coordinator.HandleLidStateChangedAsync(
            lidClosed: true,
            externalMonitorDocked: false,
            ct: ct);

        Assert.Equal(LidSleepOutcome.EphemeralZeroizedAndPoweredOff, outcome);
        Assert.True(poweredOff);
        Assert.True(ephemeralCustody.IsZeroized);
    }
}
