using System.Text;
using IntoChat.SystemLifecycle.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBSovereignOsFacts
{
    [Fact]
    public void SovereignImageContainerBuilder_RejectsForbiddenBinariesExtensionsAndShebangs()
    {
        var entries = new SovereignRootfsEntry[]
        {
            new("/bin/sh", [0x7F, (byte)'E', (byte)'L', (byte)'F'], true),
            new("/usr/bin/bash", [0x7F, (byte)'E', (byte)'L', (byte)'F'], true),
            new("/opt/intochat/init.sh", Encoding.UTF8.GetBytes("echo hi"), true),
            new("/opt/intochat/helper.py", Encoding.UTF8.GetBytes("print(1)"), false),
            new("/opt/intochat/setup.ps1", Encoding.UTF8.GetBytes("Write-Host 1"), false),
            new("/opt/intochat/custom-tool", Encoding.UTF8.GetBytes("#!/usr/bin/env sh\nexit 0"), true),
            new("/opt/intochat/IntoChat.OS.Kernel", [0x7F, (byte)'E', (byte)'L', (byte)'F'], true),
        };

        var violations = SovereignImageContainerBuilder.ValidateRootfsEntries(entries);

        Assert.Equal(6, violations.Count);
        Assert.Contains(violations, static v => v.Contains("/bin/sh", StringComparison.Ordinal));
        Assert.Contains(violations, static v => v.Contains("/usr/bin/bash", StringComparison.Ordinal));
        Assert.Contains(violations, static v => v.Contains(".sh", StringComparison.Ordinal));
        Assert.Contains(violations, static v => v.Contains(".py", StringComparison.Ordinal));
        Assert.Contains(violations, static v => v.Contains(".ps1", StringComparison.Ordinal));
        Assert.Contains(violations, static v => v.Contains("shebang", StringComparison.Ordinal));

        var spec = new SovereignImageSpec(
            "1.0.0",
            "x86_64",
            "/boot/vmlinuz",
            "/boot/initrd.img",
            entries);

        Assert.Throws<InvalidOperationException>(() => SovereignImageContainerBuilder.BuildPlan(spec));
    }

    [Fact]
    public void SovereignImageContainerBuilder_BuildsDeterministicErofsVerityUkiGptPlan()
    {
        var entries = new SovereignRootfsEntry[]
        {
            new("/opt/intochat/IntoChat.OS.Kernel", [0x7F, (byte)'E', (byte)'L', (byte)'F', 0x02], true),
            new("/opt/intochat/IntoChat.UI", [0x7F, (byte)'E', (byte)'L', (byte)'F', 0x03], true),
        };
        var spec = new SovereignImageSpec(
            "1.2.0",
            "x86_64",
            "/boot/vmlinuz-6.12",
            "/boot/initrd.erofs",
            entries);

        var planA = SovereignImageContainerBuilder.BuildPlan(spec);
        var planB = SovereignImageContainerBuilder.BuildPlan(spec);

        Assert.Equal(planA.DmVerityRootHash, planB.DmVerityRootHash);
        Assert.Equal(64, planA.DmVerityRootHash.Length);
        Assert.Equal("INTOCHAT_OS_1_2_0", planA.ErofsVolumeLabel);
        Assert.Equal("intochat-os-1.2.0-x86_64.efi", planA.UkiOutputName);
        Assert.Equal(6, planA.GptPartitions.Count);
        Assert.Contains(planA.GptPartitions, static p => p.Name == "ROOT_A" && p.Format == "erofs");
        Assert.Contains(planA.GptPartitions, static p => p.Name == "VERITY_A" && p.Format == "dm-verity");
        Assert.Equal(4, planA.BuildSteps.Count);
    }

    [Fact]
    public void Pid1Supervisor_EnforcesExponentialBackoffCircuitBreakerAndOrderedShutdown()
    {
        var services = Pid1Supervisor.CreateDefaultSovereignServices()
            .Select(s => s with
            {
                MaxRestarts = 3,
                InitialBackoff = TimeSpan.FromMilliseconds(100),
                MaxBackoff = TimeSpan.FromMilliseconds(350),
            })
            .ToArray();
        var supervisor = new Pid1Supervisor(services, static () => DateTimeOffset.UnixEpoch);

        var started = supervisor.StartAll();
        Assert.Equal(["seatd", "iwd", "bluetoothd", "pipewire", "ui/drm"], started.Select(static s => s.Name).ToArray());
        Assert.All(started, static s => Assert.Equal(SupervisedServiceStatus.Running, s.Status));

        var crash1 = supervisor.RecordCrashAndComputeBackoff("iwd", 1);
        Assert.Equal(SupervisedServiceStatus.Backoff, crash1.Status);
        Assert.Equal(TimeSpan.FromMilliseconds(100), crash1.CurrentBackoff);

        var restarted = supervisor.CompleteRestart("iwd");
        Assert.Equal(SupervisedServiceStatus.Running, restarted.Status);

        var crash2 = supervisor.RecordCrashAndComputeBackoff("iwd", 2);
        Assert.Equal(TimeSpan.FromMilliseconds(200), crash2.CurrentBackoff);

        var crash3 = supervisor.RecordCrashAndComputeBackoff("iwd", 3);
        Assert.Equal(TimeSpan.FromMilliseconds(350), crash3.CurrentBackoff);

        var crash4 = supervisor.RecordCrashAndComputeBackoff("iwd", 4);
        Assert.Equal(SupervisedServiceStatus.Faulted, crash4.Status);
        Assert.Equal(TimeSpan.Zero, crash4.CurrentBackoff);

        var blockedStart = supervisor.StartService("iwd");
        Assert.Equal(SupervisedServiceStatus.Faulted, blockedStart.Status);

        var callbackOrder = new List<string>();
        var shutdownOrder = supervisor.ShutdownAllGracefully(callbackOrder.Add);
        Assert.Equal(["ui/drm", "pipewire", "bluetoothd", "iwd", "seatd"], shutdownOrder);
        Assert.Equal(shutdownOrder, callbackOrder);
        Assert.All(supervisor.GetAllStates(), static s => Assert.Equal(SupervisedServiceStatus.Stopped, s.Status));
    }
}
