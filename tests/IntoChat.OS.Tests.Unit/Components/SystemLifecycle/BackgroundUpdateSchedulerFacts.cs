using System.Globalization;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;
using IntoChat.SystemLifecycle.Screens;

namespace IntoChat.OS.Tests.Unit.Components.SystemLifecycle;

public sealed class BackgroundUpdateSchedulerFacts
{
    private static SignedOsReleaseManifest SampleManifest(string version = "1.4.0")
        => new(
            Version: version,
            SecurityEpoch: 2,
            Architecture: "x86_64",
            RootfsImageSha256: new string('a', 64),
            DmVerityRootHash: new string('b', 64),
            SignedUkiSha256: new string('c', 64),
            CompressedBytes: 4096,
            Ed25519Signature: [1, 2, 3, 4]);

    [Fact]
    public async Task RunCycleAsync_ChecksAndStagesSilently_WhenEnabledAndOnline()
    {
        var manifest = SampleManifest("1.5.0");
        var applier = new FakeUpdateApplier(manifest);
        var options = new SystemLifecycleOptions
        {
            BackgroundUpdatesEnabled = true,
            OfflineMode = false,
            AutoRestartWhenIdle = false,
        };

        var scheduler = new BackgroundUpdateScheduler(applier, options);
        var staged = await scheduler.RunCycleAsync(TestContext.Current.CancellationToken);

        Assert.True(staged);
        Assert.Equal(1, applier.CheckCalls);
        Assert.Equal(1, applier.StageCalls);
        Assert.Equal(0, applier.ApplyCalls);
        Assert.Equal("1.5.0", scheduler.LastStagedManifest?.Version);
    }

    [Fact]
    public async Task RunCycleAsync_DoesNothing_WhenOfflineOrDisabled()
    {
        var applier = new FakeUpdateApplier(SampleManifest());
        var offlineScheduler = new BackgroundUpdateScheduler(
            applier,
            new SystemLifecycleOptions { BackgroundUpdatesEnabled = true, OfflineMode = true });

        Assert.False(await offlineScheduler.RunCycleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, applier.CheckCalls);

        var disabledScheduler = new BackgroundUpdateScheduler(
            applier,
            new SystemLifecycleOptions { BackgroundUpdatesEnabled = false, OfflineMode = false });

        Assert.False(await disabledScheduler.RunCycleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, applier.CheckCalls);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task AutoRestartWhenIdle_DefersRestart_DuringActiveVoiceRecordingOrToolRun(
        bool activeVoiceCall,
        bool activeRecording,
        bool activeToolRun)
    {
        var applier = new FakeUpdateApplier(SampleManifest("1.6.0"));
        var options = new SystemLifecycleOptions
        {
            BackgroundUpdatesEnabled = true,
            AutoRestartWhenIdle = true,
        };
        var guard = new DelegateUpdateIdleActivityGuard(
            hasActiveVoiceCall: () => activeVoiceCall,
            hasActiveRecording: () => activeRecording,
            hasActiveToolRun: () => activeToolRun);

        var scheduler = new BackgroundUpdateScheduler(applier, options, guard);
        await scheduler.RunCycleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, applier.StageCalls);
        Assert.Equal(0, applier.ApplyCalls);
        Assert.True(scheduler.LastAutoRestartDeferredByActivity);
    }

    [Fact]
    public async Task AutoRestartWhenIdle_AppliesUpdate_WhenSystemIsIdle()
    {
        var applier = new FakeUpdateApplier(SampleManifest("1.6.0"));
        var options = new SystemLifecycleOptions
        {
            BackgroundUpdatesEnabled = true,
            AutoRestartWhenIdle = true,
        };
        var guard = new DelegateUpdateIdleActivityGuard(
            hasActiveVoiceCall: () => false,
            hasActiveRecording: () => false,
            hasActiveToolRun: () => false);

        var scheduler = new BackgroundUpdateScheduler(applier, options, guard);
        await scheduler.RunCycleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, applier.StageCalls);
        Assert.Equal(1, applier.ApplyCalls);
        Assert.False(scheduler.LastAutoRestartDeferredByActivity);
    }

    [Fact]
    public async Task VelopackDesktopUpdateApplier_PrepareApplyCommandAndHandoff_PassesWaitPidAndRequestsKernelShutdown()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-upd-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var fakeUpdater = Path.Combine(tempDir, OperatingSystem.IsWindows() ? "Update.exe" : "UpdateNix");
        await File.WriteAllTextAsync(fakeUpdater, "stub", TestContext.Current.CancellationToken);

        try
        {
            string? launchedExe = null;
            IReadOnlyList<string>? launchedArgs = null;
            var shutdownRequested = false;

            var applier = new VelopackDesktopUpdateApplier(
                new Ed25519ReleaseVerifier(),
                tempDir,
                new Uri(VelopackDesktopUpdateApplier.DefaultPublicFeedUrl),
                (_, _, _) => Task.FromResult<byte[]?>(null),
                runtimeIdentifierOverride: "win-x64",
                updateExecutableOverride: fakeUpdater,
                launchUpdaterOverride: (exe, args, _) =>
                {
                    launchedExe = exe;
                    launchedArgs = args;
                    return Task.CompletedTask;
                },
                requestKernelShutdown: () => shutdownRequested = true);

            var manifest = SampleManifest("1.7.0");
            var prepared = applier.PrepareApplyCommand(manifest, waitPid: 4242);
            Assert.NotNull(prepared);
            Assert.Equal(fakeUpdater, prepared.ExecutablePath);
            Assert.Contains("--waitPid", prepared.Arguments);
            Assert.Contains("4242", prepared.Arguments);

            await applier.ApplyAndRestartAsync(manifest, TestContext.Current.CancellationToken);

            Assert.Equal(fakeUpdater, launchedExe);
            Assert.NotNull(launchedArgs);
            Assert.Contains("--waitPid", launchedArgs);
            Assert.Contains(Environment.ProcessId.ToString(CultureInfo.InvariantCulture), launchedArgs);
            Assert.True(shutdownRequested);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SystemUpdateSection_DesktopCopyUsesPlainHumanLanguage_WithoutSovereignJargon()
    {
        var snapshot = new SystemUpdateSnapshot(
            CurrentVersion: "1.2.0",
            MinimumSecurityEpoch: 3,
            ActiveSlot: OsSlot.SlotA,
            StandbySlot: OsSlot.SlotB,
            ActiveDmVerityRootHash: new string('f', 64),
            SecureBootActive: true,
            Tpm2Pcr7And11Sealed: true,
            Phase: SystemUpdatePhase.ReadyToReboot,
            ProgressPercent: 100,
            AvailableRelease: SampleManifest("1.3.0"),
            StagedSlotVersion: "1.3.0",
            LastError: null);

        var desktopSummary = SystemUpdateSection.FormatDesktopSummary(snapshot, "beta");
        Assert.Contains("Version 1.2.0", desktopSummary);
        Assert.Contains("Beta", desktopSummary);
        Assert.Contains("Update 1.3.0 ready to install", desktopSummary);
        Assert.DoesNotContain("dm-verity", desktopSummary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Slot A", desktopSummary, StringComparison.OrdinalIgnoreCase);

        var desktopPills = SystemUpdateSection.RenderStatusPills(snapshot, isSovereignOs: false, channel: "stable", autoRestartWhenIdle: true);
        Assert.NotNull(desktopPills);

        var sovereignPills = SystemUpdateSection.RenderStatusPills(snapshot, isSovereignOs: true);
        Assert.NotNull(sovereignPills);
    }

    private sealed class FakeUpdateApplier(SignedOsReleaseManifest? latest) : ISystemUpdateApplier
    {
        public string ApplierKind => "fake";
        public int CheckCalls { get; private set; }
        public int StageCalls { get; private set; }
        public int ApplyCalls { get; private set; }

        public Task<SignedOsReleaseManifest?> CheckLatestAsync(
            string currentVersion,
            long minimumSecurityEpoch,
            IReadOnlyList<Uri> peerCacheUris,
            CancellationToken ct = default)
        {
            CheckCalls++;
            return Task.FromResult(latest);
        }

        public Task<(OsSlot TargetSlot, string VerityOrPackageHash)> StageAsync(
            SignedOsReleaseManifest manifest,
            long minimumSecurityEpoch,
            IReadOnlyList<Uri> peerCacheUris,
            CancellationToken ct = default)
        {
            StageCalls++;
            return Task.FromResult((OsSlot.Unknown, manifest.RootfsImageSha256));
        }

        public Task ApplyAndRestartAsync(SignedOsReleaseManifest stagedManifest, CancellationToken ct = default)
        {
            ApplyCalls++;
            return Task.CompletedTask;
        }
    }
}
