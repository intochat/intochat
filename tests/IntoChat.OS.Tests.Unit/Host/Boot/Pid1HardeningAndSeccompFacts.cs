using System.Runtime.InteropServices;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Networking;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Unit.Host.Boot;

public sealed class Pid1HardeningAndSeccompFacts
{
    [Fact]
    public void MountEarlyFilesystems_EnforcesHidePid2AndNoExecTmpfsAndHandlesEbusyViaRemount()
    {
        var fakeMount = new FakeMountSyscall(simulateBusyTargets: ["/proc", "/run"]);
        Pid1MountsAndSysctls.MountEarlyFilesystems(fakeMount);

        var procRemount = Assert.Single(
            fakeMount.Calls,
            static c => c.Target == "/proc" && (c.Flags & Pid1MountsAndSysctls.MsRemount) != 0);
        Assert.Equal("hidepid=2,gid=0", procRemount.Data);
        Assert.NotEqual(0UL, procRemount.Flags & Pid1MountsAndSysctls.MsNoExec);

        var shmMount = Assert.Single(fakeMount.Calls, static c => c.Target == "/dev/shm");
        Assert.NotEqual(0UL, shmMount.Flags & Pid1MountsAndSysctls.MsNoExec);
    }

    [Fact]
    public void ApplyKernelLockdownSysctls_WritesPtraceScope3AndUnprivilegedBpfDisabled()
    {
        var tempSys = Path.Combine(Path.GetTempPath(), $"intochat-sysctl-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempSys, "kernel", "yama"));
            Directory.CreateDirectory(Path.Combine(tempSys, "fs"));
            Directory.CreateDirectory(Path.Combine(tempSys, "net", "ipv4", "conf", "all"));

            var applied = Pid1MountsAndSysctls.ApplyKernelLockdownSysctls(tempSys);
            Assert.True(applied >= 8);
            Assert.Equal("3", File.ReadAllText(Path.Combine(tempSys, "kernel", "yama", "ptrace_scope")).Trim());
            Assert.Equal("1", File.ReadAllText(Path.Combine(tempSys, "kernel", "unprivileged_bpf_disabled")).Trim());
            Assert.Equal("|/bin/false", File.ReadAllText(Path.Combine(tempSys, "kernel", "core_pattern")).Trim());
        }
        finally
        {
            if (Directory.Exists(tempSys))
            {
                Directory.Delete(tempSys, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Pid1SignalAndShutdownSupervisor_ReapsOnlyUntrackedOrphansAndFlushesBeforeReadOnlyRemount()
    {
        var syscalls = new FakePid1Syscalls(childPids: [101, 202, 303]);
        using var supervisor = new Pid1SignalAndShutdownSupervisor(syscalls);

        // Track PID 202 as a direct System.Diagnostics.Process child -> MUST NOT be reaped by orphan reaper!
        using var directLease = supervisor.TrackManagedChildPid(202);
        var reaped = supervisor.ReapUntrackedOrphans();

        Assert.Equal(2, reaped);
        Assert.Equal([101, 303], syscalls.WaitedPids);
        Assert.DoesNotContain(202, syscalls.WaitedPids);

        var events = new List<string>();
        syscalls.EventLog = events;
        supervisor.RegisterPreUnmountFlush(_ =>
        {
            events.Add("flush-relate-and-brainlog");
            return Task.CompletedTask;
        });
        supervisor.RequestExitIntent(Pid1ExitIntent.RebootIntoUpdatedSlot);

        await supervisor.ExecuteFinalShutdownAsync("/var/lib/intochat", invokeKernelRebootSyscall: true, TestContext.Current.CancellationToken);
        Assert.Equal(
            ["flush-relate-and-brainlog", "sync", "remount-ro:/var/lib/intochat", "sync", "reboot:RebootIntoUpdatedSlot"],
            events);
    }

    [Fact]
    public void SovereignFirewallPolicy_DefaultDropsWanAndIsolatesGpuVethAndNonKernelUids()
    {
        var rules = SovereignFirewallPolicy.RenderAtomicNftablesRuleset(
            new FirewallParameters(WireGuardUdpListenPort: 51820, MeshMtlsTcpPort: 7443));

        Assert.Contains("type filter hook input priority 0; policy drop;", rules, StringComparison.Ordinal);
        Assert.Contains("tcp dport { 22, 5080, 5355, 139, 445 } drop", rules, StringComparison.Ordinal);
        Assert.Contains("iifname \"wg-mesh0\" tcp dport 7443 accept", rules, StringComparison.Ordinal);
        Assert.Contains("iifname \"veth-gpu0\" oifname != \"wg-personal0\" drop", rules, StringComparison.Ordinal);
        Assert.Contains("meta skuid { 1002, 1003, 1001 } drop", rules, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HardwareWatchdogAndBootCommitter_CommitsSlotOnlyAfterDrmFirstFrameAndAlwaysRemountsEspReadOnly()
    {
        var tempEsp = Path.Combine(Path.GetTempPath(), $"intochat-esp-{Guid.NewGuid():N}");
        try
        {
            var efiLinux = Path.Combine(tempEsp, "EFI", "Linux");
            Directory.CreateDirectory(efiLinux);
            File.WriteAllText(Path.Combine(efiLinux, "intochat-b+2-1.efi"), "signed-uki-slot-b");

            var mounts = new FakeMountSyscall([]);
            var watchdog = new FakeWatchdog();
            await using var committer = new HardwareWatchdogAndBootCommitter("b", tempEsp, watchdog, mounts, timeoutSeconds: 30);

            Assert.True(watchdog.IsOpen);
            Assert.Equal(30, watchdog.TimeoutSeconds);

            var committedEarly = committer.UpdateHealthAndTryCommit(static h => h with
            {
                OrleansSiloReady = true,
                CustodyValidated = true,
                GpuProbeCompleted = true,
            });
            Assert.False(committedEarly);
            Assert.True(File.Exists(Path.Combine(efiLinux, "intochat-b+2-1.efi")));

            var committedOnFrame1 = committer.TryNotifyDrmReadinessDatagram("READY=1\nFIRST_FRAME_NS=380000000\n");
            Assert.True(committedOnFrame1);
            Assert.True(File.Exists(Path.Combine(efiLinux, "intochat-b.efi")));
            Assert.False(File.Exists(Path.Combine(efiLinux, "intochat-b+2-1.efi")));

            // Final mount syscall on ESP must leave /boot read-only (MS_RDONLY)!
            Assert.NotEqual(0UL, mounts.Calls[^1].Flags & Pid1MountsAndSysctls.MsRdOnly);
        }
        finally
        {
            if (Directory.Exists(tempEsp))
            {
                Directory.Delete(tempEsp, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(Architecture.X64)]
    [InlineData(Architecture.Arm64)]
    public void SeccompSandboxFilter_BlocksPtraceBpfIoUringMountAndAfInetWhileAdmittingAfUnixAndReadWrite(Architecture arch)
    {
        var filter = SeccompBpfProgram.BuildSandboxFilter(arch);
        var (expectedArch, ptraceNr, bpfNr, ioUringNr, mountNr, socketNr, readNr) = arch == Architecture.X64
            ? (SeccompBpfProgram.AuditArchX86_64, 101U, 321U, 425U, 165U, SeccompBpfProgram.SocketSyscallX64, 0U)
            : (SeccompBpfProgram.AuditArchAarch64, 117U, 280U, 425U, 40U, SeccompBpfProgram.SocketSyscallArm64, 63U);

        // 32-bit i386 syscall ABI bypass attempt is killed immediately!
        Assert.Equal(
            SeccompBpfProgram.SeccompRetKillProcess,
            SeccompBpfProgram.EvaluateFilter(filter, SeccompBpfProgram.AuditArchI386, readNr));

        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, ptraceNr));
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, bpfNr));
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, ioUringNr));
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, mountNr));

        // socket(AF_INET = 2) & socket(AF_INET6 = 10) -> EPERM; socket(AF_UNIX = 1) -> ALLOW
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, socketNr, 2));
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, socketNr, 10));
        Assert.Equal(SeccompBpfProgram.SeccompRetAllow, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, socketNr, 1));
        Assert.Equal(SeccompBpfProgram.SeccompRetAllow, SeccompBpfProgram.EvaluateFilter(filter, expectedArch, readNr));
    }

    [Fact]
    public async Task AuthenticatedClockSynchronizer_RejectsRogueNtpClockRewindBelowMonotonicFloor()
    {
        var floor = new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);
        var fakeClock = new FakeClock(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)); // Drained CMOS battery
        var rogueProbe = new FakeTimeProbe(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero)); // 42-day rewind attack!

        using var sync = new AuthenticatedClockSynchronizer(
            rogueProbe,
            buildFloorUtc: floor,
            persistedBrainLogEpochUtc: floor.AddHours(2),
            clock: fakeClock);

        var rewindAttempt = await sync.SynchronizeOnceAsync(TestContext.Current.CancellationToken);
        Assert.False(rewindAttempt.Updated);
        // Drained CMOS clock was clamped forward to monotonic floor, and rogue rewind was rejected!
        Assert.Equal(floor.AddHours(2), fakeClock.Current);

        rogueProbe.NextUtc = floor.AddHours(5);
        var validAdvance = await sync.SynchronizeOnceAsync(TestContext.Current.CancellationToken);
        Assert.True(validAdvance.Updated);
        Assert.Equal(floor.AddHours(5), fakeClock.Current);
    }

    [Fact]
    public void SovereignRingJournal_RedactsVaultSecretsAndNeverWritesDiskInEphemeralMode()
    {
        var secretSource = new StubSecretSource(["sk-sovereign-ultra-secret-9911"]);
        using var journal = new SovereignRingJournal(
            SovereignBootMode.Ephemeral,
            secretSource: secretSource,
            encryptedLogDirectory: Path.Combine(Path.GetTempPath(), "must-not-be-created-" + Guid.NewGuid().ToString("N")),
            maxBytesOverride: 512);

        Assert.True(journal.IsRamOnly);
        var logger = journal.CreateLogger("Pid1.Boot");
        logger.LogInformation("Connecting with token sk-sovereign-ultra-secret-9911 to peer.");

        var entry = Assert.Single(journal.SnapshotEntries());
        Assert.DoesNotContain("sk-sovereign-ultra-secret-9911", entry.RedactedMessage, StringComparison.Ordinal);
        Assert.Contains(SovereignRingJournal.RedactedToken, entry.RedactedMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Pid1DaemonSupervisor_DefaultSpecsSuperviseRootlessCompartmentRuntimeOverVarLibCompartments()
    {
        var cmdline = KernelCmdlineParser.Parse("intochat.mode=installed intochat.slot=a", []);
        var specs = Pid1DaemonSupervisor.BuildDefaultSpecs(cmdline, "/run/intochat/kernel.sock");

        var compartmentSpec = Assert.Single(
            specs,
            static s => string.Equals(s.Name, Pid1DaemonSupervisor.CompartmentRuntimeDaemonName, StringComparison.Ordinal));
        Assert.True(compartmentSpec.RespawnOnCrash);
        Assert.Contains("--rootless", compartmentSpec.Arguments);
        Assert.Contains(compartmentSpec.Arguments, static a => a.Contains(Pid1DaemonSupervisor.CompartmentsDataRoot, StringComparison.Ordinal));
        Assert.Equal("1", compartmentSpec.ExtraEnvironment["INTOCHAT_COMPARTMENT_ROOTLESS"]);
        Assert.Equal($"{Pid1DaemonSupervisor.CompartmentsDataRoot}/projects", compartmentSpec.ExtraEnvironment["PROJECTS_ROOT"]);
        Assert.Equal($"{Pid1DaemonSupervisor.CompartmentsDataRoot}/state", compartmentSpec.ExtraEnvironment["STATE_DIR"]);
        Assert.Equal($"{Pid1DaemonSupervisor.CompartmentsRuntimeDir}/orchestrator.sock", compartmentSpec.ExtraEnvironment["DEVCONTAINER_ORCHESTRATOR_SOCKET"]);
    }

    private sealed class FakeMountSyscall(IEnumerable<string> simulateBusyTargets) : IMountSyscall
    {
        private readonly HashSet<string> _busyOnce = [.. simulateBusyTargets];
        public List<(string Source, string Target, string FsType, ulong Flags, string? Data)> Calls { get; } = [];

        public void EnsureDirectory(string path, int octalPermissions = 493) { }

        public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
        {
            Calls.Add((source, target, filesystemType, mountFlags, data));
            if ((mountFlags & Pid1MountsAndSysctls.MsRemount) == 0 && _busyOnce.Remove(target))
            {
                errno = Pid1MountsAndSysctls.ErrnoBusy;
                return -1;
            }

            errno = 0;
            return 0;
        }
    }

    private sealed class FakePid1Syscalls(IReadOnlyList<int> childPids) : IPid1SystemCalls
    {
        public int CurrentPid => 1;
        public List<int> WaitedPids { get; } = [];
        public List<string>? EventLog { get; set; }

        public int SetChildSubreaper() => 0;
        public IReadOnlyList<int> ListChildPids(int parentPid) => childPids;

        public bool TryWaitSpecificPidNoHang(int pid, out int exitStatus)
        {
            WaitedPids.Add(pid);
            exitStatus = 0;
            return true;
        }

        public void SyncFilesystems() => EventLog?.Add("sync");

        public int RemountReadOnly(string mountPoint)
        {
            EventLog?.Add($"remount-ro:{mountPoint}");
            return 0;
        }

        public int RebootSystem(Pid1ExitIntent intent)
        {
            EventLog?.Add($"reboot:{intent}");
            return 0;
        }
    }

    private sealed class FakeWatchdog : IWatchdogDevice
    {
        public bool IsOpen { get; private set; }
        public int TimeoutSeconds { get; private set; }
        public int KeepAliveCount { get; private set; }
        public bool MagicCloseWritten { get; private set; }
        public void OpenAndConfigure(int timeoutSeconds) { IsOpen = true; TimeoutSeconds = timeoutSeconds; }
        public void PulseKeepAlive() => KeepAliveCount++;
        public void DisarmGracefully() { MagicCloseWritten = true; IsOpen = false; }
        public void Dispose() => IsOpen = false;
    }

    private sealed class FakeClock(DateTimeOffset initial) : ISystemClockSetter
    {
        public DateTimeOffset Current { get; private set; } = initial;
        public DateTimeOffset GetCurrentUtc() => Current;
        public void SetRealtimeClockUtc(DateTimeOffset verifiedUtc) => Current = verifiedUtc;
    }

    private sealed class FakeTimeProbe(DateTimeOffset? next) : IAuthenticatedTimeProbe
    {
        public DateTimeOffset? NextUtc { get; set; } = next;
        public Task<DateTimeOffset?> FetchAuthenticatedUtcAsync(CancellationToken ct) => Task.FromResult(NextUtc);
    }

    private sealed class StubSecretSource(IReadOnlyList<string> secrets) : ISecretValueSource
    {
        public ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken)
            => ValueTask.FromResult(secrets);
    }
}
