using System.Runtime.InteropServices;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.Tpm2;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Networking;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;

namespace IntoChat.OS.Tests.Unit.Sovereign;

/// <summary>
/// Pure fast Sovereign OS security invariants (Invariants 2..6 from Section 6 of the Sovereign IntoChat OS Master Plan #971).
/// </summary>
public sealed class SovereignSecurityInvariantsFacts
{
    private static string RepoRoot => DistributionOptions.FindRepoRoot();

    [Fact]
    public void Invariant2_ZeroShellInterpreterPackageManagerOrSshdExistsInImage()
    {
        var tempStage = Path.Combine(Path.GetTempPath(), $"intochat-inv2-{Guid.NewGuid():N}");
        try
        {
            var staged = SovereignRootfsStager.StageMinimalZeroShellRootfs(
                RepoRoot,
                tempStage,
                [0x7F, (byte)'E', (byte)'L', (byte)'F', 1],
                [0x7F, (byte)'E', (byte)'L', (byte)'F', 2],
                [0x7F, (byte)'E', (byte)'L', (byte)'F', 3]);
            Assert.NotEmpty(staged.DeterministicErofsBytes);

            // Injecting a #!/bin/sh script MUST immediately fail RootfsForbiddenBinaryScanner!
            File.WriteAllText(Path.Combine(tempStage, "usr", "lib", "intochat", "escape.helper"), "#!/bin/sh\necho pwn\n");
            var violations = RootfsForbiddenBinaryScanner.ScanViolations(tempStage);
            Assert.Contains(violations, static v => v.Contains("shebang", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempStage))
            {
                Directory.Delete(tempStage, recursive: true);
            }
        }
    }

    [Fact]
    public void Invariant3_Pid1KernelIsNativeAotWithStrictWxMemory()
    {
        var kconfigPath = Path.Combine(RepoRoot, "eng", "os-image", "kernel", "linux-6.12-sovereign.x86_64.config");
        var violations = KernelConfigPolicyValidator.ValidateConfigText(File.ReadAllText(kconfigPath));
        Assert.Empty(violations);

        var mounts = Pid1MountsAndSysctls.EarlyVirtualMounts;
        var runMount = Assert.Single(mounts, static m => m.Target == "/run");
        var shmMount = Assert.Single(mounts, static m => m.Target == "/dev/shm");
        Assert.NotEqual(0UL, runMount.MountFlags & Pid1MountsAndSysctls.MsNoExec);
        Assert.NotEqual(0UL, shmMount.MountFlags & Pid1MountsAndSysctls.MsNoExec);
    }

    [Fact]
    public void Invariant4_DynamicCodeExecutesOnlyInSeccompNetlessConfinedSandbox()
    {
        var spec = new ConfinementSpec(
            SandboxId: "inv4-sbx",
            ExecutablePath: "/usr/lib/intochat/unithost/IntoChat.OS.Sandbox",
            Arguments: ["--unit-host"],
            WorkingDirectory: "/tmp/sbx-work",
            ReadOnlyPaths: [],
            ReadWritePaths: [],
            CleanEnvironment: new Dictionary<string, string>(),
            Network: NetworkPolicy.None);

        var bwrapArgs = PosixSandboxCommandBuilder.BuildBubblewrapArguments(spec, seccompFd: 9);
        Assert.Contains("--unshare-net", bwrapArgs);
        Assert.Contains("--cap-drop", bwrapArgs);
        Assert.Contains("--seccomp", bwrapArgs);

        var bpf = SeccompBpfProgram.BuildSandboxFilter(Architecture.X64);
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(bpf, SeccompBpfProgram.AuditArchX86_64, 101)); // ptrace
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(bpf, SeccompBpfProgram.AuditArchX86_64, 321)); // bpf
        Assert.Equal(SeccompBpfProgram.SeccompRetEperm, SeccompBpfProgram.EvaluateFilter(bpf, SeccompBpfProgram.AuditArchX86_64, 41, 2)); // socket(AF_INET)
        Assert.Equal(SeccompBpfProgram.SeccompRetKillProcess, SeccompBpfProgram.EvaluateFilter(bpf, SeccompBpfProgram.AuditArchI386, 1)); // 32-bit bypass killed
    }

    [Fact]
    public void Invariant5_GpuAndNvidiaPairJailHasZeroDefaultRouteAndZeroWanEgress()
    {
        var topology = new GpuJailTopology();
        var plan = GpuNamespaceJailManager.BuildProvisioningPlan(topology);
        Assert.DoesNotContain(plan, static step => step.Args.Contains("default", StringComparer.Ordinal));
        Assert.Contains(plan, static step => step.Binary == "nft" && step.Args.Contains("drop", StringComparer.Ordinal));

        var hostNft = SovereignFirewallPolicy.RenderAtomicNftablesRuleset(new FirewallParameters(WireGuardUdpListenPort: 51820));
        Assert.Contains("iifname \"veth-gpu0\" oifname != \"wg-personal0\" drop", hostNft, StringComparison.Ordinal);
    }

    [Fact]
    public void Invariant6_StateVolumeAndBrainKeysAreTpm2SealedWithZeroPlaintextKeyFiles()
    {
        var fakeTpm = new Pcr7Tpm2TransportEmulator();
        var custody = new LinuxTpm2MasterKeyCustody(fakeTpm.OpenTransport);
        var sealedBlob = custody.Wrap("account-owner", "purpose:sovereign-brain", "brain-root-custody-secret"u8.ToArray());
        var unsealed = custody.Unwrap("account-owner", "purpose:sovereign-brain", sealedBlob);
        Assert.Equal("brain-root-custody-secret"u8.ToArray(), unsealed);

        // Mutating PCR 7 (Secure Boot / evil-maid tamper) MUST fail closed!
        fakeTpm.TamperPcr7();
        Assert.Throws<Tpm2CustodyException>(() => custody.Unwrap("account-owner", "purpose:sovereign-brain", sealedBlob));
    }
}
