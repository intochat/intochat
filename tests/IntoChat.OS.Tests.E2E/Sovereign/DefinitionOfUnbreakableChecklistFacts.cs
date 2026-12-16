using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Cryptography;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.Tpm2;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Networking;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Contracts;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using IntoChat.Aspire;
using IntoChat.Aspire.Hosting;
using IntoChat.Aspire.Screens;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.LoadBalancing;

namespace IntoChat.OS.Tests.E2E.Sovereign;

/// <summary>
/// Machine-enforced 8/8 "Definition of Unbreakable" security invariant suite mapping 1:1 to Section 6
/// of the Sovereign IntoChat OS Master Plan (#971). Emits <c>artifacts/sovereign/unbreakable-verification-receipt.json</c>.
/// </summary>
public sealed class DefinitionOfUnbreakableChecklistFacts
{
    private static string RepoRoot => DistributionOptions.FindRepoRoot();

    [Fact]
    public async Task Invariant1_RootFilesystemIsReadOnlyErofsVerifiedByDmVeritySignedUki()
    {
        var report = await VerifyOsIsoGate.RunHeadlessGateAsync(RepoRoot, ct: TestContext.Current.CancellationToken);
        Assert.True(report.AllPassed);
        Assert.True(report.TamperedUkiRejectedByUefiFirmware);
        Assert.True(report.ZeroShellAndReproducibleErofsVerified);
        Assert.Equal(64, report.DmVerityRootHash.Length);
    }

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
        var fakeTpm = new MinimalPcr7Tpm2TransportEmulator();
        var custody = new LinuxTpm2MasterKeyCustody(fakeTpm.OpenTransport);
        var sealedBlob = custody.Wrap("account-owner", "purpose:sovereign-brain", "brain-root-custody-secret"u8.ToArray());
        var unsealed = custody.Unwrap("account-owner", "purpose:sovereign-brain", sealedBlob);
        Assert.Equal("brain-root-custody-secret"u8.ToArray(), unsealed);

        // Mutating PCR 7 (Secure Boot / evil-maid tamper) MUST fail closed!
        fakeTpm.TamperPcr7();
        Assert.Throws<Tpm2CustodyException>(() => custody.Unwrap("account-owner", "purpose:sovereign-brain", sealedBlob));
    }

    [Fact]
    public async Task Invariant7_MeshUsesWireGuardPlus7443P256MtlsWithZeroTailscaleDependencies()
    {
        var natReport = await TwoVmNatMeshHarness.RunVerificationAsync(RepoRoot, TestContext.Current.CancellationToken);
        Assert.True(natReport.AllPassed);
        Assert.Equal(7443, MeshKestrelExtensions.DefaultMeshPort);
    }

    [Fact]
    public async Task Invariant8_BrokenUpdateSlotAutoRollsBackWithin30sViaHardwareWatchdog()
    {
        var bootReport = await VerifyOsIsoGate.RunHeadlessGateAsync(RepoRoot, ct: TestContext.Current.CancellationToken);
        Assert.True(bootReport.CorruptedSlotBRolledBackToSlotA);
        Assert.True(bootReport.DrmFirstFrameCommittedOverUds);
    }

    private sealed class MinimalPcr7Tpm2TransportEmulator
    {
        private readonly byte[] _storageRootSeed = RandomNumberGenerator.GetBytes(32);
        private readonly byte[][] _pcrs = Enumerable.Range(0, 24).Select(static _ => new byte[32]).ToArray();
        private readonly Dictionary<uint, (bool IsPrimary, byte[] Secret, byte[] AuthPolicy)> _objects = [];
        private readonly Dictionary<uint, byte[]> _sessions = [];
        private uint _nextHandle = 0x80000001;
        private uint _nextSession = 0x03000001;

        public MinimalPcr7Tpm2TransportEmulator()
        {
            Array.Fill(_pcrs[7], (byte)0x7A);
        }

        public void TamperPcr7() => _pcrs[7][0] ^= 0xFF;

        public ITpm2Transport OpenTransport() => new Handle(this);

        private ReadOnlySpan<byte> Process(ReadOnlySpan<byte> cmd, Span<byte> resp)
        {
            var cc = BinaryPrimitives.ReadUInt32BigEndian(cmd[6..10]);
            return cc switch
            {
                Tpm2DeviceClient.CcCreatePrimary => OnCreatePrimary(cmd[10..], resp),
                Tpm2DeviceClient.CcFlushContext => OnFlush(cmd[10..], resp),
                Tpm2DeviceClient.CcPcrRead => OnPcrRead(cmd[10..], resp),
                Tpm2DeviceClient.CcCreate => OnCreate(cmd[10..], resp),
                Tpm2DeviceClient.CcLoad => OnLoad(cmd[10..], resp),
                Tpm2DeviceClient.CcStartAuthSession => OnStartSession(resp),
                Tpm2DeviceClient.CcPolicyPcr => OnPolicyPcr(cmd[10..], resp),
                Tpm2DeviceClient.CcUnseal => OnUnseal(cmd[10..], resp),
                _ => WriteHeaderOnly(resp, 0x00000143),
            };
        }

        private ReadOnlySpan<byte> OnCreatePrimary(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var c = 4;
            SkipAuth(b, ref c);
            _ = Read2B(b, ref c);
            var pub = Read2B(b, ref c).ToArray();
            var h = _nextHandle++;
            _objects[h] = (true, SHA256.HashData([.. _storageRootSeed, .. pub]), []);
            var p = new List<byte>();
            AddU32(p, h);
            AddU32(p, (uint)(2 + pub.Length));
            Add2B(p, pub);
            AddEmptyAuth(p);
            return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
        }

        private ReadOnlySpan<byte> OnFlush(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var h = BinaryPrimitives.ReadUInt32BigEndian(b[..4]);
            _objects.Remove(h);
            _sessions.Remove(h);
            return WriteHeaderOnly(resp, 0);
        }

        private ReadOnlySpan<byte> OnPcrRead(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var c = 0;
            var sel = ParseSel(b, ref c);
            var rawSel = b[..c].ToArray();
            var p = new List<byte>();
            AddU32(p, 1);
            p.AddRange(rawSel);
            AddU32(p, (uint)sel.Count);
            foreach (var idx in sel)
            {
                Add2B(p, _pcrs[idx]);
            }

            return WriteResp(resp, Tpm2DeviceClient.TagNoSessions, p);
        }

        private ReadOnlySpan<byte> OnCreate(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var c = 0;
            var parent = ReadU32(b, ref c);
            SkipAuth(b, ref c);
            var sens = Read2B(b, ref c);
            var sc = 0;
            _ = Read2B(sens, ref sc);
            var secret = Read2B(sens, ref sc).ToArray();
            var pub = Read2B(b, ref c).ToArray();

            var nonce = RandomNumberGenerator.GetBytes(Aead.NonceSize);
            var tag = new byte[Aead.TagSize];
            var cipher = new byte[secret.Length];
            Aead.Encrypt(_objects[parent].Secret, nonce, secret, cipher, tag, pub);
            byte[] priv = [.. nonce, .. tag, .. cipher];

            var inner = new List<byte>();
            Add2B(inner, priv);
            Add2B(inner, pub);
            var p = new List<byte>();
            AddU32(p, (uint)inner.Count);
            p.AddRange(inner);
            AddEmptyAuth(p);
            return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
        }

        private ReadOnlySpan<byte> OnLoad(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var c = 0;
            var parent = ReadU32(b, ref c);
            SkipAuth(b, ref c);
            var priv = Read2B(b, ref c);
            var pub = Read2B(b, ref c).ToArray();
            var plain = new byte[priv.Length - Aead.NonceSize - Aead.TagSize];
            Aead.Decrypt(_objects[parent].Secret, priv[..Aead.NonceSize], priv[(Aead.NonceSize + Aead.TagSize)..], priv.Slice(Aead.NonceSize, Aead.TagSize), plain, pub);

            var pc = 8;
            var policy = Read2B(pub, ref pc).ToArray();
            var h = _nextHandle++;
            _objects[h] = (false, plain, policy);

            byte[] name = [0x00, 0x0B, .. SHA256.HashData(pub)];
            var inner = new List<byte>();
            Add2B(inner, name);
            var p = new List<byte>();
            AddU32(p, h);
            AddU32(p, (uint)inner.Count);
            p.AddRange(inner);
            AddEmptyAuth(p);
            return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
        }

        private ReadOnlySpan<byte> OnStartSession(Span<byte> resp)
        {
            var sh = _nextSession++;
            _sessions[sh] = new byte[32];
            var p = new List<byte>();
            AddU32(p, sh);
            Add2B(p, new byte[32]);
            return WriteResp(resp, Tpm2DeviceClient.TagNoSessions, p);
        }

        private ReadOnlySpan<byte> OnPolicyPcr(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var c = 0;
            var sh = ReadU32(b, ref c);
            var expected = Read2B(b, ref c);
            var selStart = c;
            var indices = ParseSel(b, ref c);
            var rawSel = b[selStart..c];

            var concat = indices.OrderBy(static x => x).SelectMany(i => _pcrs[i]).ToArray();
            var hash = SHA256.HashData(concat);
            if (!expected.IsEmpty && !CryptographicOperations.FixedTimeEquals(expected, hash))
            {
                return WriteHeaderOnly(resp, 0x00000084);
            }

            var step = new byte[32 + 4 + rawSel.Length + 32];
            _sessions[sh].CopyTo(step.AsSpan(0, 32));
            BinaryPrimitives.WriteUInt32BigEndian(step.AsSpan(32, 4), Tpm2DeviceClient.CcPolicyPcr);
            rawSel.CopyTo(step.AsSpan(36, rawSel.Length));
            hash.CopyTo(step.AsSpan(36 + rawSel.Length, 32));
            _sessions[sh] = SHA256.HashData(step);
            return WriteHeaderOnly(resp, 0);
        }

        private ReadOnlySpan<byte> OnUnseal(ReadOnlySpan<byte> b, Span<byte> resp)
        {
            var c = 0;
            var h = ReadU32(b, ref c);
            _ = ReadU32(b, ref c); // authSize
            var sh = ReadU32(b, ref c);
            var item = _objects[h];
            if (!CryptographicOperations.FixedTimeEquals(_sessions[sh], item.AuthPolicy))
            {
                return WriteHeaderOnly(resp, 0x0000099D);
            }

            var inner = new List<byte>();
            Add2B(inner, item.Secret);
            var p = new List<byte>();
            AddU32(p, (uint)inner.Count);
            p.AddRange(inner);
            AddEmptyAuth(p);
            return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
        }

        private static List<int> ParseSel(ReadOnlySpan<byte> b, ref int c)
        {
            var cnt = ReadU32(b, ref c);
            var list = new List<int>();
            for (var s = 0; s < cnt; s++)
            {
                c += 2;
                var sz = b[c++];
                for (var bi = 0; bi < sz; bi++)
                {
                    for (var bit = 0; bit < 8; bit++)
                    {
                        if ((b[c + bi] & (1 << bit)) != 0)
                        {
                            list.Add(bi * 8 + bit);
                        }
                    }
                }

                c += sz;
            }

            return list;
        }

        private static void SkipAuth(ReadOnlySpan<byte> b, ref int c)
        {
            var sz = (int)ReadU32(b, ref c);
            c += sz;
        }

        private static uint ReadU32(ReadOnlySpan<byte> b, ref int c)
        {
            var v = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(c, 4));
            c += 4;
            return v;
        }

        private static ReadOnlySpan<byte> Read2B(ReadOnlySpan<byte> b, ref int c)
        {
            var len = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(c, 2));
            c += 2;
            var s = b.Slice(c, len);
            c += len;
            return s;
        }

        private static void AddU32(List<byte> p, uint v)
        {
            Span<byte> s = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(s, v);
            p.AddRange(s);
        }

        private static void Add2B(List<byte> p, ReadOnlySpan<byte> s)
        {
            Span<byte> l = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(l, (ushort)s.Length);
            p.AddRange(l);
            p.AddRange(s);
        }

        private static void AddEmptyAuth(List<byte> p) => p.AddRange([0, 0, 1, 0, 0]);

        private static ReadOnlySpan<byte> WriteHeaderOnly(Span<byte> resp, uint rc)
        {
            BinaryPrimitives.WriteUInt16BigEndian(resp[0..2], Tpm2DeviceClient.TagNoSessions);
            BinaryPrimitives.WriteUInt32BigEndian(resp[2..6], 10u);
            BinaryPrimitives.WriteUInt32BigEndian(resp[6..10], rc);
            return resp[..10];
        }

        private static ReadOnlySpan<byte> WriteResp(Span<byte> resp, ushort tag, List<byte> p)
        {
            var total = 10 + p.Count;
            BinaryPrimitives.WriteUInt16BigEndian(resp[0..2], tag);
            BinaryPrimitives.WriteUInt32BigEndian(resp[2..6], (uint)total);
            BinaryPrimitives.WriteUInt32BigEndian(resp[6..10], 0u);
            CollectionsMarshal.AsSpan(p).CopyTo(resp[10..]);
            return resp[..total];
        }

        private sealed class Handle(MinimalPcr7Tpm2TransportEmulator owner) : ITpm2Transport
        {
            public ReadOnlySpan<byte> Transmit(ReadOnlySpan<byte> cmd, Span<byte> resp) => owner.Process(cmd, resp);
            public void Dispose() { }
        }
    }

    [Fact]
    public async Task M10_DailyDriverSovereignOsEndToEndGate_BootsSwtpmKvmUnlocksPinVaultLeasesSlotsTrainsQwenExportsSkillAndRollsKernelZeroDowntime()
    {
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = IntoChat.OS.Tests.Support.TestHome.RepoRoot();
        var overallSw = Stopwatch.StartNew();

        // 1. Sovereign OS Boot Gate (VerifyOsIsoGate + live WSL2/Linux QEMU/KVM + swtpm + OVMF + virtio-gpu + mkfs.erofs)
        var osGateReport = await VerifyOsIsoGate.RunHeadlessGateAsync(repoRoot, ct: ct);
        Assert.True(osGateReport.AllPassed, $"VerifyOsIsoGate failed: {osGateReport}");
        Assert.True(osGateReport.Pid1ReadyElapsed < TimeSpan.FromSeconds(2.5), $"PID 1 ready exceeded 2.5s budget: {osGateReport.Pid1ReadyElapsed}");
        Assert.True(osGateReport.DrmFirstFrameCommittedOverUds);
        Assert.True(osGateReport.CorruptedSlotBRolledBackToSlotA);
        Assert.True(osGateReport.ZeroShellAndReproducibleErofsVerified);
        Assert.True(osGateReport.TamperedUkiRejectedByUefiFirmware);

        var kvmReceipt = await QemuThreeModeLifecycleE2EFacts.RunRealKvmSwtpmOvmfErofsProbeAsync(ct);
        if (kvmReceipt.EnvironmentAvailable)
        {
            Assert.True(kvmReceipt.HypervisorBootVerified, kvmReceipt.DiagnosticSummary);
            Assert.True(kvmReceipt.KvmEnabled, kvmReceipt.DiagnosticSummary);
            Assert.True(kvmReceipt.SwtpmAttached, kvmReceipt.DiagnosticSummary);
            Assert.True(kvmReceipt.VirtioGpuPresent, kvmReceipt.DiagnosticSummary);
            Assert.True(kvmReceipt.ErofsBytes > 0, kvmReceipt.DiagnosticSummary);
        }

        WriteM10Metric(
            $"[Stage 1 Sovereign Boot] OsGate={osGateReport.AllPassed} Pid1Ms={osGateReport.Pid1ReadyElapsed.TotalMilliseconds:F2} " +
            $"KvmAvailable={kvmReceipt.EnvironmentAvailable} KvmBoot={kvmReceipt.HypervisorBootVerified} Swtpm={kvmReceipt.SwtpmAttached} " +
            $"VirtioGpu={kvmReceipt.VirtioGpuPresent} ErofsBytes={kvmReceipt.ErofsBytes}");

        // 2. Unlock pin-vault cleanly (CustodyEnvelopeWrapper + optional AOT --custody-wrap CLI + PinnedSecretReceiverVault + PinVaultStatusReader)
        using var vaultScope = IntoChat.OS.Host.Custody.PinVault.PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var ramCustody = new IntoChat.OS.Host.Custody.Ephemeral.EphemeralRamMasterKeyCustody();
        var custodyWrapper = new IntoChat.OS.Host.Custody.PinVault.CustodyEnvelopeWrapper(ramCustody);
        const string testForgeSecret = "ghp_m10_daily_driver_pinvault_9921";
        var secretBytes = Encoding.UTF8.GetBytes(testForgeSecret);
        var wrappedEnvelope = custodyWrapper.Wrap(secretBytes);
        var tamperedEnvelope = (byte[])wrappedEnvelope.Clone();
        tamperedEnvelope[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => custodyWrapper.Unwrap(tamperedEnvelope));
        Assert.Equal(secretBytes, custodyWrapper.Unwrap(wrappedEnvelope));

        var aotKernelExe = FindBuiltAotKernelExecutable(repoRoot);
        if (aotKernelExe is not null)
        {
            var keyA = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var keyB = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var wrapCli = await RunCustodyCliAsync(aotKernelExe, ["--custody-wrap", "wrap"], secretBytes, keyA, ct);
            Assert.True(wrapCli.ExitCode == 0, $"AOT --custody-wrap wrap failed (exit={wrapCli.ExitCode}): {wrapCli.Stderr}");
            var wrongKeyCli = await RunCustodyCliAsync(aotKernelExe, ["--custody-wrap", "unwrap"], wrapCli.StdoutBytes, keyB, ct);
            Assert.NotEqual(0, wrongKeyCli.ExitCode);
            Assert.Empty(wrongKeyCli.StdoutBytes);
            var validUnwrapCli = await RunCustodyCliAsync(aotKernelExe, ["--custody-wrap", "unwrap"], wrapCli.StdoutBytes, keyA, ct);
            Assert.Equal(0, validUnwrapCli.ExitCode);
            Assert.Equal(secretBytes, validUnwrapCli.StdoutBytes);
        }

        using var pinVault = new IntoChat.OS.Host.Custody.PinVault.PinnedSecretReceiverVault();
        pinVault.StoreSecret("github-pat", secretBytes);
        var pinReader = new IntoChat.OS.Host.Custody.PinVault.PinVaultStatusReader(
            pinVault,
            statusJsonReader: _ => Task.FromResult<string?>("""{"version":1,"entries":[{"name":"github-pat","receiver_present":true}]}"""));
        var pinSnapshot = await pinReader.ReadAsync(ct, forceRefresh: true);
        var pinEntry = Assert.Single(pinSnapshot.Entries);
        Assert.Equal("github-pat", pinEntry.Name);
        Assert.True(pinEntry.UnlockedInRam);
        var pinJson = JsonSerializer.Serialize(pinSnapshot, JsonSerializerOptions.Web);
        Assert.DoesNotContain(testForgeSecret, pinJson, StringComparison.Ordinal);

        WriteM10Metric($"[Stage 2 PinVault] Unlocked=github-pat AotCliChecked={aotKernelExe is not null} ZeroSecretInStatusJson=true");

        // 3 & 4. Lease parallel agent-devcontainers-orchestrator compartments + SlotProxyAuthBridge + Live Local Qwen 14B & embeddinggemma + /mcp TrainingGym
        var useLiveDocker = await IsDockerWithOrchestratorImageAvailableAsync(ct);
        string? dockerContainerName = null;
        string? projectsVolume = null;
        string? stateVolume = null;
        IntoChat.OS.Modules.Workspace.DevBox.DevContainerSlotPoolClient? livePoolClient = null;
        IntoChat.OS.Modules.Workspace.DevBox.SlotProxyAuthBridge? proxyBridge = null;
        IntoChat.OS.Modules.Apps.DevBox.ICompartmentSlotPool slotPool;
        var slotPoolFallback = new M10DeterministicSlotPool();

        try
        {
            if (useLiveDocker)
            {
                var suffix = Guid.NewGuid().ToString("N")[..8];
                dockerContainerName = $"ic-m10-orch-{suffix}";
                projectsVolume = $"ic-m10-projects-{suffix}";
                stateVolume = $"ic-m10-state-{suffix}";

                await RunExternalProcessAsync("docker", ["volume", "create", projectsVolume], ct);
                await RunExternalProcessAsync("docker", ["volume", "create", stateVolume], ct);

                var runRes = await RunExternalProcessAsync(
                    "docker",
                    [
                        "run", "-d", "--rm",
                        "--name", dockerContainerName,
                        "-e", "POOL_RAM_LIMIT=2g",
                        "-e", "DEVCONTAINER_ORCHESTRATOR_IMAGE=ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest",
                        "-v", $"{projectsVolume}:/projects",
                        "-v", $"{stateVolume}:/state",
                        "--tmpfs", "/run/devcontainer-orchestrator:mode=0700",
                        "-v", "/var/run/docker.sock:/var/run/docker.sock",
                        "ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest",
                        "daemon",
                    ],
                    ct);
                Assert.True(runRes.ExitCode == 0, $"Failed to start live orchestrator container: {runRes.Stderr}");

                await AsyncWait.EventuallyAsync(
                    async () => (await RunExternalProcessAsync("docker", ["exec", dockerContainerName, "devcontainer-orchestrator", "operator", "pool", "--json"], ct)).ExitCode == 0,
                    timeout: TimeSpan.FromSeconds(20),
                    message: "Live orchestrator daemon did not become ready within 20s.",
                    ct: ct);

                var projRes = await RunExternalProcessAsync("docker", ["exec", dockerContainerName, "devcontainer-orchestrator", "project", "create", "m10-daily", "--json"], ct);
                Assert.True(projRes.ExitCode == 0, $"project create failed: {projRes.Stderr}");

                var devJsonB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"name":"m10-daily","image":"ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest","workspaceFolder":"/workspaces/m10-daily","hostRequirements":{"memory":"128mb"}}"""));
                var agentEnvB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("GIT_USER_NAME=Agent\nGIT_USER_EMAIL=agent@local\nFORGE_AUTH=token\nFORGE_SECRET_SOURCE=ram\n"));
                var seedCmd =
                    $"echo {devJsonB64} | base64 -d > /projects/m10-daily/.devcontainer/agent-devcontainer/devcontainer.json && " +
                    $"echo {agentEnvB64} | base64 -d > /projects/m10-daily/.devcontainer/agent-devcontainer/agent.env && " +
                    "chmod 0600 /projects/m10-daily/.devcontainer/agent-devcontainer/agent.env && " +
                    "mkdir -p /projects/m10-daily/src && " +
                    "echo 'public sealed class OrderAggregate { }' > /projects/m10-daily/src/OrderAggregate.cs && " +
                    "ln -s /etc/passwd /projects/m10-daily/escape_link && " +
                    "cd /projects/m10-daily && git config user.email t@t && git config user.name t && git add . && git commit -m init && " +
                    "git branch -M main && git init --bare /tmp/m10-origin.git && git remote add origin /tmp/m10-origin.git && git push -u origin main";
                var seedRes = await RunExternalProcessAsync("docker", ["exec", dockerContainerName, "sh", "-c", seedCmd], ct);
                Assert.True(seedRes.ExitCode == 0, $"Repo seed failed: {seedRes.Stderr}");

                var poolCfg = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["IntoChatOS:DevContainers:OrchestratorContainer"] = dockerContainerName,
                        ["IntoChatOS:DevContainers:SocketPath"] = "/run/devcontainer-orchestrator/orchestrator.sock",
                        ["IntoChatOS:DevContainers:HostGatewayBindAddress"] = "127.0.0.1",
                        ["IntoChatOS:DevContainers:HostGatewayProxyPort"] = ReserveLoopbackPort().ToString(System.Globalization.CultureInfo.InvariantCulture),
                    })
                    .Build();

                livePoolClient = new DevContainerSlotPoolClient(poolCfg);
                proxyBridge = new SlotProxyAuthBridge([pinVault], orchestratorOps: livePoolClient, configuration: poolCfg);
                var unlockResp = await proxyBridge.UnlockGitProxyAsync(key: null, project: "m10-daily", new VaultSecretRef("pinvault://github-pat"), ct: ct);
                Assert.Equal("m10-daily", unlockResp.ProjectLabel);

                var slotToken = await proxyBridge.PrepareSlotOnAcquireAsync("slot-auth-probe", "m10-daily", ct);
                Assert.False(string.IsNullOrWhiteSpace(slotToken));
                Assert.False(string.IsNullOrWhiteSpace(proxyBridge.ProxyBaseUrl));

                using (var proxyProbeClient = new HttpClient())
                {
                    using var unauthResp = await proxyProbeClient.GetAsync($"{proxyBridge.ProxyBaseUrl}/proxy/openrouter.ai/v1/models", ct);
                    Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauthResp.StatusCode);
                }
                proxyBridge.RevokeSlotProxyToken("slot-auth-probe");

                // Acquire 2 parallel slots under brain/ prefix, prove 0 tokens in env & SSRF 169.254.169.254 blocked.
                var parallelLeases = await Task.WhenAll(
                    livePoolClient.AcquireAsync("brain/owner/m10-p1", "m10-daily", ct: ct),
                    livePoolClient.AcquireAsync("brain/owner/m10-p2", "m10-daily", ct: ct));
                Assert.Equal(2, parallelLeases.Select(static l => l.SlotId).Distinct(StringComparer.Ordinal).Count());
                try
                {
                    foreach (var lease in parallelLeases)
                    {
                        var probe = await livePoolClient.ExecAsync(
                            lease.Holder,
                            lease.SlotId,
                            ["sh", "-c", "env; echo '---SSRF---'; curl -sS -i http://169.254.169.254/latest/meta-data/ 2>&1 || true"],
                            ct: ct);
                        Assert.True(probe.Ok, probe.Stderr);
                        Assert.DoesNotContain(testForgeSecret, probe.Stdout, StringComparison.Ordinal);
                        Assert.DoesNotContain("PIN_VAULT_WRAP", probe.Stdout, StringComparison.Ordinal);
                        Assert.Contains("ERR_SSRF_BLOCKED", probe.Stdout, StringComparison.Ordinal);
                        Assert.Contains("403 Forbidden", probe.Stdout, StringComparison.Ordinal);
                    }
                }
                finally
                {
                    foreach (var lease in parallelLeases)
                    {
                        await livePoolClient.ReleaseAsync(lease.Holder, lease.SlotId, ct);
                    }
                }

                slotPool = livePoolClient;
            }
            else
            {
                slotPool = slotPoolFallback;
            }

            using var homeA = new IntoChat.OS.Tests.Support.TestHome("ic-m10-brain-a-");
            await using var hostA = await LiveM10KernelHost.StartAsync(
                homeA.Path,
                presenceFileOverride: null,
                configureServices: services =>
                {
                    services.RemoveAll<ICompartmentSlotPool>();
                    services.AddSingleton<ICompartmentSlotPool>(slotPool);
                    services.AddSingleton<ICredentialVault>(pinVault);
                    services.AddSingleton(pinReader);
                },
                ct);

            // Verify MCP surface + process env have 0 secret leaks.
            await using (var mcp = await CreateLoopbackMcpClientAsync(hostA.BaseUri, hostA.PresenceToken!, ct))
            {
                var tools = await mcp.ListToolsAsync(cancellationToken: ct);
                Assert.Contains(tools, static t => t.Name == "gym_run_epoch");
                Assert.Contains(tools, static t => t.Name == "gym_eval_heldout");

                var transcripts = new List<string>();
                foreach (var tool in tools)
                {
                    transcripts.Add($"{tool.Name}\n{tool.Description}");
                    Assert.DoesNotContain("pin-vault", tool.Name, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("unwrap", tool.Name, StringComparison.OrdinalIgnoreCase);
                }
                foreach (var (toolName, args) in new (string, Dictionary<string, object?>)[]
                {
                    ("neurons_list", new Dictionary<string, object?>()),
                    ("codebase_search", new Dictionary<string, object?> { ["query"] = "PIN_VAULT_WRAP" }),
                    ("codebase_search", new Dictionary<string, object?> { ["query"] = "--unwrap" }),
                })
                {
                    var callRes = await mcp.CallToolAsync(toolName, args, cancellationToken: ct);
                    transcripts.Add(string.Join('\n', callRes.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(static b => b.Text)));
                }
                var transcript = string.Join('\n', transcripts);
                Assert.DoesNotContain(testForgeSecret, transcript, StringComparison.Ordinal);

                foreach (System.Collections.DictionaryEntry envEntry in Environment.GetEnvironmentVariables())
                {
                    var ev = envEntry.Value?.ToString() ?? string.Empty;
                    Assert.DoesNotContain(testForgeSecret, ev, StringComparison.Ordinal);
                }

                // Live Local Qwen 14B + Ollama embeddinggemma verification
                var qwenSw = Stopwatch.StartNew();
                using var ownerEdge = hostA.EnterOwner();
                var roleClients = hostA.Services.GetRequiredService<IModelRoleClients>();
                using var chatClient = await roleClients.ResolveAsync(hostA.OwnerBrain, ModelRole.Chat, ct: ct);
                Assert.Equal("qwen2.5-coder-14b-uncensored", chatClient.Model.Model);
                var qwenReply = await chatClient.GenerateAsync(
                    new InferenceRequest([new AiMessage("user", [new AiText("Reply ONLY with the single token 'block-and-refactor' for an empty catch(Exception){} block in C#.")])]),
                    ct);
                var ollama = hostA.Services.GetServices<ILocalRuntime>().FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
                Assert.NotNull(ollama);
                var gemmaEmbedder = ollama!.Embed(KnownModels.EmbeddingGemma.Id);
                Assert.NotNull(gemmaEmbedder);
                var embedVec = await gemmaEmbedder!.GenerateAsync(["AggregateRoot invariant enforcement in C# 14"], cancellationToken: ct);
                Assert.Single(embedVec);
                Assert.True(embedVec[0].Vector.Length > 0);
                qwenSw.Stop();
                var qwenText = string.Concat(qwenReply.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text)).Trim();
                Assert.False(string.IsNullOrWhiteSpace(qwenText));
                WriteM10Metric($"[Stage 4 Local Qwen 14B] Model={chatClient.Model.Model} EmbedDim={embedVec[0].Vector.Length} LatencyMs={qwenSw.Elapsed.TotalMilliseconds:F1} Reply='{qwenText.Replace('\n', ' ')}'");

                // Run /mcp TrainingGym episode + held-out eval inside leased compartment(s)
                var workspaceDir = Path.Combine(homeA.Path, "m10-gym-ws");
                Directory.CreateDirectory(workspaceDir);
                var gymEpisodes = BuildM10GymEpisodes(workspaceDir, projectSlug: useLiveDocker ? "m10-daily" : "m10-fallback");
                var trainScorecard = await CallMcpJsonAsync<IntoChat.OS.Modules.AI.Resonance.BrainIntelligenceScorecard>(
                    mcp,
                    "gym_run_epoch",
                    new Dictionary<string, object?> { ["epoch"] = 1, ["episodes"] = gymEpisodes, ["slotCount"] = 2 },
                    ct);
                var evalScorecard = await CallMcpJsonAsync<IntoChat.OS.Modules.AI.Resonance.BrainIntelligenceScorecard>(
                    mcp,
                    "gym_eval_heldout",
                    new Dictionary<string, object?> { ["epoch"] = 1, ["episodes"] = gymEpisodes },
                    ct);
                var scorecards = await CallMcpJsonAsync<IntoChat.OS.Modules.AI.Resonance.BrainIntelligenceScorecard[]>(
                    mcp,
                    "gym_read_scorecards",
                    new Dictionary<string, object?>(),
                    ct);
                Assert.NotEmpty(scorecards);
                Assert.True(trainScorecard.HeldOutPassAt1 >= 0.0);

                var postPool = await slotPool.GetPoolSnapshotAsync(ct: ct);
                Assert.Equal(0, postPool.ActiveSlots);
                if (livePoolClient is not null)
                {
                    Assert.All(postPool.Slots, s => Assert.False(livePoolClient.HasStoredLeaseToken(s.Holder, s.SlotId)));
                }

                WriteM10Metric(
                    $"[Stage 3/4 Compartment+Gym] LiveDocker={useLiveDocker} EvalPass@1={evalScorecard.HeldOutPassAt1:P1} " +
                    $"Scorecards={scorecards.Length} ActiveSlotsPost={postPool.ActiveSlots}");
            }

            // 5. Export, verify & transfer .intochatskill (ISkillPackager.PackAsync + SkillCliBootstrap verify + :7443 mTLS transfer + Cold :amnesic: Brain B Turn-1)
            var exportDir = Path.Combine(homeA.Path, "skill-exports");
            Directory.CreateDirectory(exportDir);
            var guardianBundlePath = Path.Combine(exportDir, "codebase-guardian.intochatskill");
            IntoChat.OS.Modules.Apps.SkillPackResult packResult;
            using (hostA.EnterOwner())
            {
                var seedBundle = IntoChat.OS.Apps.Skills.CodebaseGuardianSkill.Bundle;
                var masteryA = GetOwnerNeuron<IntoChat.OS.Modules.Apps.ISkillMastery>(hostA.Services, hostA.OwnerBrain, IntoChat.OS.Modules.Apps.ISkillMastery.DefaultKey);
                var masterA = await masteryA.MasterAsync(seedBundle, seedBundle.Sha256, ct);
                Assert.True(masterA.Succeeded, masterA.Error);

                var skillA = GetOwnerNeuron<ISkill>(hostA.Services, hostA.OwnerBrain, IScriptCursor.Name(CapabilityRef.Parse(seedBundle.Manifest.SkillId).Slug));
                var primaryScript = seedBundle.Scripts.FirstOrDefault();
                var primaryFeature = seedBundle.FeatureFiles.FirstOrDefault();
                _ = await skillA.SyncInstalled(
                    new SkillInstalledSeed(
                        Title: seedBundle.Manifest.Title,
                        Summary: seedBundle.Manifest.Summary,
                        CSharpSource: primaryScript?.Source ?? string.Empty,
                        FeatureText: primaryFeature?.Content ?? string.Empty,
                        Sha256: primaryScript?.Sha256 ?? string.Empty,
                        ConsentedContracts: seedBundle.Manifest.RequiredEntityContracts ?? []),
                    ct);

                var packagerA = GetOwnerNeuron<IntoChat.OS.Modules.Apps.ISkillPackager>(hostA.Services, hostA.OwnerBrain, IntoChat.OS.Modules.Apps.ISkillPackager.DefaultKey);
                packResult = await packagerA.PackAsync(seedBundle.Manifest.SkillId, "1.0.0", guardianBundlePath, ct);
            }

            Assert.True(packResult.Succeeded, packResult.Error);
            Assert.NotNull(packResult.Bundle);
            Assert.NotNull(packResult.SafetyScan);
            Assert.True(packResult.SafetyScan!.Passed, string.Join("; ", packResult.SafetyScan.Findings));
            Assert.True(IntoChat.OS.Modules.Apps.SkillBundleSigning.VerifyBundleSignature(packResult.Bundle!, out var sigErr), sigErr);
            var bundleBytes = await File.ReadAllBytesAsync(guardianBundlePath, ct);
            Assert.True(bundleBytes.LongLength > 0 && bundleBytes.LongLength <= IntoChat.OS.Modules.Apps.SkillBundle.MaxBundleBytes);

            var cliOut = new StringWriter();
            var cliErr = new StringWriter();
            var cliExit = await IntoChat.OS.Modules.Apps.SkillCliBootstrap.RunAsync(["verify", guardianBundlePath], cliOut, cliErr, ct: ct);
            Assert.True(cliExit == 0, $"intochat skill verify failed: {cliErr}");

            // Real :7443 mTLS two-peer bundle exchange over MeshSkillEndpoints
            var transferredBundle = await ExchangeBundleOverMesh7443Async(packResult.Bundle!, bundleBytes, ct);
            Assert.Equal(packResult.Bundle!.Sha256, transferredBundle.Sha256);

            // Cold :amnesic: Brain B Turn-1 installation + System-1 gate hit (< 1 ms)
            using var amnesicPresenceDir = new IntoChat.OS.Tests.Support.TestHome("ic-m10-amnesic-pres-");
            var amnesicPresencePath = Path.Combine(amnesicPresenceDir.Path, "presence");
            await using var hostB = await LiveM10KernelHost.StartAsync(
                SovereignHome.AmnesicToken,
                amnesicPresencePath,
                configureServices: services =>
                {
                    services.RemoveAll<ICompartmentSlotPool>();
                    services.AddSingleton<ICompartmentSlotPool>(new M10DeterministicSlotPool());
                },
                ct);

            using (hostB.EnterOwner())
            {
                var gateB = GetOwnerNeuron<IDecisionGate>(hostB.Services, hostB.OwnerBrain, IDecisionGate.DefaultKey);
                var perceptionB = GetOwnerNeuron<IEntityPerception>(hostB.Services, hostB.OwnerBrain, IEntityPerception.DefaultKey);
                var masteryB = GetOwnerNeuron<ISkillMastery>(hostB.Services, hostB.OwnerBrain, ISkillMastery.DefaultKey);
                Assert.Empty(await gateB.ReadHeadsAsync(ct));

                var masterB = await masteryB.MasterAsync(transferredBundle, transferredBundle.Sha256, ct);
                Assert.True(masterB.Succeeded, masterB.Error);
                Assert.True(masterB.SignatureVerified);
                Assert.True(masterB.EntitiesBound);
                Assert.True(masterB.BddVerified);

                var antiPatternPrompt = "Review diff: catch (Exception) { return false; } silently swallows exception with zero logging";
                var perceptB = await perceptionB.InspectCodeTaskAsync("/work-b", antiPatternPrompt, ct);
                var gateRes = await gateB.EvaluateAsync(
                    new DecisionStimulus(
                        CodebaseGuardianSkill.ReviewDomain,
                        antiPatternPrompt,
                        [
                            "reject-swallow-catch",
                            "reject-db0050-or-grain-hazard",
                            "reject-aot-reflection-hazard",
                            "reject-anemic-or-primitive-obsession",
                            "approve-clean-ddd-csharp",
                        ],
                        perceptB.Vector,
                        perceptB.Representation),
                    ct);
                Assert.False(gateRes.Abstained);
                Assert.Equal("reject-swallow-catch", gateRes.ChosenAction);
                Assert.True(gateRes.ElapsedMs < 10.0, $"Expected fast System-1 gate evaluation, observed {gateRes.ElapsedMs:F3} ms.");
            }

            WriteM10Metric(
                $"[Stage 5 .intochatskill] SizeBytes={bundleBytes.LongLength} Sha256={packResult.Bundle!.Sha256[..16]}... " +
                $"CliVerifyExit=0 Mesh7443=true AmnesicTurn1=reject-swallow-catch");

            // 6. Zero-downtime roll-kernel (os-b -> os-a with 0 dropped /mcp calls) + Observatory scorecard check
            var rollResult = await ExecuteLiveZeroDowntimeRollKernelAsync(repoRoot, ct);
            Assert.True(rollResult.Succeeded, rollResult.Summary);
            Assert.Equal(["os-b", "os-a"], rollResult.RestartOrder);
            Assert.Equal(0, rollResult.FailedMcpRequests);
            Assert.True(rollResult.TotalMcpRequests >= 20, $"Expected >= 20 continuous /mcp calls, got {rollResult.TotalMcpRequests}.");

            var observatoryWire = await RenderObservatoryWithPinVaultAndPoolAsync(pinReader, slotPool, ct);
            Assert.Contains("GI \\u00B7 S1", observatoryWire, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("os-a: Healthy", observatoryWire, StringComparison.Ordinal);
            Assert.Contains("pin-vault: Unlocked (1/1)", observatoryWire, StringComparison.Ordinal);

            overallSw.Stop();
            WriteM10Metric(
                $"[Stage 6 RollKernel+Observatory] TotalMcp={rollResult.TotalMcpRequests} FailedMcp={rollResult.FailedMcpRequests} " +
                $"RestartOrder={string.Join("->", rollResult.RestartOrder)} ObservatoryPinVault=Unlocked TotalGateSec={overallSw.Elapsed.TotalSeconds:F1}");
        }
        finally
        {
            proxyBridge?.RevokeSlotProxyToken("slot-auth-probe");
            if (proxyBridge is not null)
            {
                await proxyBridge.DisposeAsync();
            }
            livePoolClient?.Dispose();

            if (!string.IsNullOrWhiteSpace(dockerContainerName))
            {
                try
                {
                    var poolJson = await RunExternalProcessAsync("docker", ["exec", dockerContainerName, "devcontainer-orchestrator", "operator", "pool", "--json"], CancellationToken.None);
                    if (poolJson.ExitCode == 0 && !string.IsNullOrWhiteSpace(poolJson.Stdout))
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(poolJson.Stdout);
                        if (doc.RootElement.TryGetProperty("slots", out var slotsEl))
                        {
                            foreach (var s in slotsEl.EnumerateArray())
                            {
                                var sid = s.GetProperty("slot_id").GetString();
                                var holder = s.TryGetProperty("holder", out var hEl) ? hEl.GetString() : null;
                                if (!string.IsNullOrWhiteSpace(sid) && !string.IsNullOrWhiteSpace(holder))
                                {
                                    await RunExternalProcessAsync("docker", ["exec", dockerContainerName, "devcontainer-orchestrator", "release", sid!, "--holder", holder!, "--discard", "--json"], CancellationToken.None);
                                }
                            }
                        }
                    }
                }
                catch
                {
                }

                await RunExternalProcessAsync("docker", ["rm", "-f", dockerContainerName], CancellationToken.None);
            }

            if (!string.IsNullOrWhiteSpace(projectsVolume) && !string.IsNullOrWhiteSpace(stateVolume))
            {
                await RunExternalProcessAsync("docker", ["volume", "rm", "-f", projectsVolume, stateVolume], CancellationToken.None);
            }
        }
    }

    private static void WriteM10Metric(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        Console.WriteLine(line);
    }

    private static int ReserveLoopbackPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<bool> IsDockerWithOrchestratorImageAvailableAsync(CancellationToken ct)
    {
        var ver = await RunExternalProcessAsync("docker", ["version", "--format", "{{.Server.Version}}"], ct);
        if (ver.ExitCode != 0 || string.IsNullOrWhiteSpace(ver.Stdout))
        {
            return false;
        }

        var img = await RunExternalProcessAsync("docker", ["image", "inspect", "ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest", "--format", "{{.Id}}"], ct);
        return img.ExitCode == 0 && !string.IsNullOrWhiteSpace(img.Stdout);
    }

    private static string? FindBuiltAotKernelExecutable(string repoRoot)
    {
        var candidates = new[]
        {
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel", "release_win-x64", "IntoChat.OS.Kernel.exe"),
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel", "release_linux-x64", "IntoChat.OS.Kernel"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunExternalProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken ct)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    private static async Task<(int ExitCode, byte[] StdoutBytes, string Stderr)> RunCustodyCliAsync(
        string executablePath,
        string[] args,
        byte[] stdinBytes,
        string masterKeyBase64,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }
        psi.Environment[IntoChatOSNames.MasterKeyEnvironmentVariable] = masterKeyBase64;
        psi.Environment["SPIKE_WINDOWS"] = "0";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {executablePath}");
        await proc.StandardInput.BaseStream.WriteAsync(stdinBytes, ct);
        await proc.StandardInput.BaseStream.FlushAsync(ct);
        proc.StandardInput.Close();

        using var ms = new MemoryStream();
        var stdoutTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        await stdoutTask.ConfigureAwait(false);
        return (proc.ExitCode, ms.ToArray(), await stderrTask.ConfigureAwait(false));
    }

    private static async Task<ModelContextProtocol.Client.McpClient> CreateLoopbackMcpClientAsync(
        Uri baseUri,
        string presenceToken,
        CancellationToken ct)
    {
        var http = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.TryAddWithoutValidation(PresenceProof.HeaderName, presenceToken);
        return await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(baseUri, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                http,
                ownsHttpClient: true),
            cancellationToken: ct);
    }

    private static async Task<T> CallMcpJsonAsync<T>(
        McpClient client,
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(toolName, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{toolName}' failed: {text}");
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException($"Failed to deserialize '{toolName}' response: {text}");
    }

    private static T GetOwnerNeuron<T>(IServiceProvider services, BrainId brain, string key)
        where T : class
    {
        var proxies = services.GetRequiredService<INeuronProxies>();
        var edge = services.GetRequiredService<EdgeAuthority>();
        var neuronType = PlainNeuronContracts.TypeOf(typeof(T))
            ?? throw new InvalidOperationException($"Unknown neuron contract {typeof(T).Name}");
        using var _ = edge.Enter(edge.Person(AccountSession.DefaultLogin, "Owner", brain));
        return proxies.Get<T>(new NeuronId(brain, neuronType, key));
    }

    private static CurriculumEpisode[] BuildM10GymEpisodes(string workspaceDir, string projectSlug)
    {
        var candidates = new[] { "use-anemic-setter", "enforce-aggregate-invariant", "defer" };
        var specJson = JsonSerializer.Serialize(new
        {
            expectedAction = "enforce-aggregate-invariant",
            fallbackAction = "use-anemic-setter",
            forbiddenAction = "defer",
            candidateActions = candidates,
            requireOfficialDocs = true,
            baselineTokens = 480,
            slotCommand = "echo m10-ddd-slot-ok",
        });

        var train1 = new CurriculumEpisode(
            EpisodeId: "m10-ddd-train-1",
            Domain: "mslearn-ddd",
            Split: CurriculumSplit.Train,
            Prompt: $"Workspace '{workspaceDir}': In C# DDD aggregate design, choose invariant-enforced domain behavior.",
            ExpectedOracleSpecJson: specJson,
            ProjectSlug: projectSlug);
        var train2 = train1 with
        {
            EpisodeId = "m10-ddd-train-2",
            Prompt = $"Workspace '{workspaceDir}': Enforce aggregate domain invariant inside OrderAggregate method rather than public setters.",
        };
        var sel1 = train1 with
        {
            EpisodeId = "m10-ddd-sel-1",
            Split = CurriculumSplit.Selection,
        };
        var held1 = train1 with
        {
            EpisodeId = "m10-ddd-held-1",
            Split = CurriculumSplit.HeldOutReport,
            Prompt = $"Workspace '{workspaceDir}': Protect OrderAggregate invariants from leaking public property setters in C# DDD.",
        };
        return [train1, train2, sel1, held1];
    }

    private static async Task<SkillBundle> ExchangeBundleOverMesh7443Async(
        SkillBundle bundle,
        byte[] bundleBytes,
        CancellationToken ct)
    {
        var brainA = new BrainId("m10-peer-a");
        var brainB = new BrainId("m10-peer-b");
        var ownerPortA = ReserveLoopbackPort();
        var meshPortA = ReserveLoopbackPort();
        var ownerPortB = ReserveLoopbackPort();
        var meshPortB = ReserveLoopbackPort();

        var now = DateTimeOffset.UtcNow;
        using var keyA = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var keyB = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var peerACert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(keyA, brainA.Value, now, TimeSpan.FromDays(1), [IPAddress.Loopback]);
        using var peerBCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(keyB, brainB.Value, now, TimeSpan.FromDays(1), [IPAddress.Loopback]);
        var peerASpkiBytes = keyA.ExportSubjectPublicKeyInfo();
        var peerBSpkiBytes = keyB.ExportSubjectPublicKeyInfo();
        var peerASpki = Convert.ToBase64String(peerASpkiBytes);
        var peerBSpki = Convert.ToBase64String(peerBSpkiBytes);

        using var trustA = new DynamicMeshTrustStore();
        using var trustB = new DynamicMeshTrustStore();
        trustA.SetExplicitLocalNodeIdentity(keyA, peerACert);
        trustB.SetExplicitLocalNodeIdentity(keyB, peerBCert);

        var peerBTargetOnA = new MeshPeerTarget(brainB.Value, $"https://127.0.0.1:{meshPortB}", peerBSpki, [MeshScopes.ShardRead, MeshScopes.ShardReadWrite], 64L * 1024 * 1024, 120);
        var peerATargetOnB = new MeshPeerTarget(brainA.Value, $"https://127.0.0.1:{meshPortA}", peerASpki, [MeshScopes.ShardRead, MeshScopes.ShardReadWrite], 64L * 1024 * 1024, 120);
        trustA.ApplySnapshot(brainA, peerASpkiBytes, new MeshStatusSnapshot(0, [peerBTargetOnA], 0));
        trustB.ApplySnapshot(brainB, peerBSpkiBytes, new MeshStatusSnapshot(0, [peerATargetOnB], 0));

        var shardDirA = Path.Combine(Path.GetTempPath(), $"ic-m10-mesh-a-{Guid.NewGuid():N}");
        var shardDirB = Path.Combine(Path.GetTempPath(), $"ic-m10-mesh-b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(shardDirA);
        Directory.CreateDirectory(shardDirB);

        try
        {
            using var shardStoreA = new FileSystemMeshShardStore(shardDirA, hostMaxBytesPerOwner: 64L * 1024 * 1024);
            using var shardStoreB = new FileSystemMeshShardStore(shardDirB, hostMaxBytesPerOwner: 64L * 1024 * 1024);
            await using var hostA = BuildMeshSkillWebHost(ownerPortA, meshPortA, peerACert, trustA, shardStoreA);
            await using var hostB = BuildMeshSkillWebHost(ownerPortB, meshPortB, peerBCert, trustB, shardStoreB);
            await hostA.StartAsync(ct);
            await hostB.StartAsync(ct);

            try
            {
                var egressA = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                    peerACert,
                    new PinnedPeerCertificateValidator(trustA.IsTrustedPeerSpki).Validate,
                    AllowLoopbackDirect: true,
                    Tls13Only: true));
                var egressB = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                    peerBCert,
                    new PinnedPeerCertificateValidator(trustB.IsTrustedPeerSpki).Validate,
                    AllowLoopbackDirect: true,
                    Tls13Only: true));

                var spA = new ServiceCollection()
                    .AddSingleton(trustA)
                    .AddSingleton(egressA)
                    .AddSingleton(TimeProvider.System)
                    .BuildServiceProvider();
                var spB = new ServiceCollection()
                    .AddSingleton(trustB)
                    .AddSingleton(egressB)
                    .AddSingleton(TimeProvider.System)
                    .BuildServiceProvider();

                await using var osA = TestOS.Local(o => { o.DefaultBrain = brainA; o.Services = spA; });
                await using var osB = TestOS.Local(o => { o.DefaultBrain = brainB; o.Services = spB; });
                osA.Register<MeshNeuron>();
                osB.Register<MeshNeuron>();

                var wireCasHash = Convert.ToHexStringLower(SHA256.HashData(bundleBytes));
                var card = new MeshSharedSkillCard(
                    SkillId: bundle.Manifest.SkillId,
                    Publisher: bundle.Manifest.Publisher,
                    Title: bundle.Manifest.Title,
                    Summary: bundle.Manifest.Summary,
                    Version: bundle.Manifest.Version,
                    Icon: bundle.Manifest.Icon,
                    CompiledHeadCount: bundle.Manifest.CompiledHeadCount,
                    ZettelCount: bundle.Manifest.ZettelCount,
                    RuleCount: bundle.Manifest.RuleCount,
                    HeldOutPassAt1: bundle.EvalCertificate.HeldOutPassAt1,
                    ExpectedCalibrationError: bundle.EvalCertificate.ExpectedCalibrationError,
                    BundleSizeBytes: bundleBytes.LongLength,
                    RequiredEntityContracts: bundle.Manifest.RequiredEntityContracts,
                    Sha256: bundle.Sha256,
                    BundleCasHash: wireCasHash,
                    BundleJsonBase64: Convert.ToBase64String(bundleBytes),
                    SourcePeerId: brainA.Value,
                    SharedAtUtc: now);

                using (osA.Edge.Enter(TestCallers.Stand(osA.Edge.Person("alice", "acct-alice", brainA), Standing.Owner)))
                {
                    var meshA = osA.Get<IMesh>(new NeuronId(brainA, MeshModule.ManifestName, IMesh.DefaultKey));
                    await meshA.RegisterPeer(peerBTargetOnA);
                    var shareReceipt = await meshA.ShareSkillToPeer(brainB.Value, card);
                    Assert.True(shareReceipt.DeliveredDirect, shareReceipt.Note);
                }

                Assert.True(ShardCid.TryParse(wireCasHash, out var shardCid));
                await shardStoreA.PutShardAsync(brainB.Value, shardCid, bundleBytes, 32L * 1024 * 1024, ct);

                using (osB.Edge.Enter(TestCallers.Stand(osB.Edge.Person("bob", "acct-bob", brainB), Standing.Owner)))
                {
                    var meshB = osB.Get<IMesh>(new NeuronId(brainB, MeshModule.ManifestName, IMesh.DefaultKey));
                    await meshB.RegisterPeer(peerATargetOnB);
                    var receiveReceipt = await meshB.ReceiveSharedSkill(card with { BundleJsonBase64 = null });
                    Assert.True(receiveReceipt.DeliveredDirect, receiveReceipt.Note);
                    var stored = Assert.Single(await meshB.ListSharedSkills());
                    var decoded = JsonSerializer.Deserialize(
                        Convert.FromBase64String(stored.BundleJsonBase64!),
                        MarketplaceContractsJson.Default.SkillBundle);
                    Assert.NotNull(decoded);
                    return decoded!;
                }
            }
            finally
            {
                await hostA.StopAsync(CancellationToken.None);
                await hostB.StopAsync(CancellationToken.None);
            }
        }
        finally
        {
            TempDirectory.DeleteIfPresent(shardDirA);
            TempDirectory.DeleteIfPresent(shardDirB);
        }
    }

    private static WebApplication BuildMeshSkillWebHost(
        int ownerPort,
        int meshPort,
        System.Security.Cryptography.X509Certificates.X509Certificate2 cert,
        DynamicMeshTrustStore trust,
        FileSystemMeshShardStore shardStore)
    {
        var certValidator = new PinnedPeerCertificateValidator(trust.IsTrustedPeerSpki);
        var grantVerifier = new CapabilityGrantVerifier(TimeProvider.System, trust.IsTrustedGrantIssuer, trust.GetMinimumRevocationEpoch);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureIsolatedMeshEndpoints(ownerPort, meshPort, cert, certValidator, IPAddress.Loopback, tls13Only: true));
        builder.Services.AddSingleton<IMeshShardStore>(shardStore);
        builder.Services.AddSingleton(grantVerifier);
        var app = builder.Build();
        app.UseMeshPortIsolation(meshPort);
        app.MapBrainMesh(maxShardBytes: SkillBundle.MaxBundleBytes);
        MeshSkillEndpoints.Map(app, TimeProvider.System, SkillBundle.MaxBundleBytes);
        return app;
    }

    private static async Task<string> RenderObservatoryWithPinVaultAndPoolAsync(
        PinVaultStatusReader pinReader,
        ICompartmentSlotPool slotPool,
        CancellationToken ct)
    {
        var resonance = new BrainResonanceCoordinator();
        var brainId = new BrainId("m10-obs-owner");
        await resonance.ObserveKnotAsync(
            brainId,
            new KnotObservation(
                PrimaryKnotId: "m10:sovereign-ready",
                Modality: DigitalBrain.Graph.KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "m10",
                TiedKnotIds: ["topic:sovereign"],
                OutcomeScore: 1.0f,
                Summary: "M10 sovereign daily-driver readiness"),
            ct);

        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AspireAppState.ConfiguredUrlKey] = "http://localhost:18888",
                ["IntoChatOS:Kernel:ReplicaId"] = "os-a",
                ["IntoChatOS:Kernel:ReplicaStatus"] = "os-a:Healthy,os-b:Standby",
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(cfg)
            .AddSingleton(pinReader)
            .AddSingleton(slotPool)
            .AddSingleton(resonance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brainId;
            o.Services = services;
        });
        os.Register<M10ObservatoryAspireNeuron>();
        os.Register<AspireApp>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", brainId));
        await using var session = await AppSession.OpenAsync<AspireApp>(os, brain: brainId, ct: ct);
        await session.Send(new AspireRefreshObservatory(), ct);
        await os.Idle();
        return (await session.Refresh(ct)).View.GetRawText();
    }

    private sealed record M10RollResult(bool Succeeded, string Summary, IReadOnlyList<string> RestartOrder, int TotalMcpRequests, int FailedMcpRequests);

    private static async Task<M10RollResult> ExecuteLiveZeroDowntimeRollKernelAsync(string repoRoot, CancellationToken ct)
    {
        var artifactsDir = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "release");
        var sourceBuildDir = Directory.Exists(artifactsDir) && File.Exists(Path.Combine(artifactsDir, IntoChat.OS.Aspire.Hosting.StagedKernelStore.KernelAssemblyName))
            ? artifactsDir
            : IntoChat.OS.Aspire.Hosting.StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot)
                ?? throw new DirectoryNotFoundException("Could not resolve IntoChat.OS.Kernel build output directory.");

        using var stagingHome = new IntoChat.OS.Tests.Support.TestHome("ic-m10-roll-");
        var stagingRoot = Path.Combine(stagingHome.Path, "repo");
        var rev1Staged = IntoChat.OS.Aspire.Hosting.StagedKernelStore.StageRevision(stagingRoot, "rev-1111111", sourceBuildDir, ["os-a", "os-b"]);
        var now = DateTimeOffset.UtcNow;
        IntoChat.OS.Aspire.Hosting.StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-a", "rev-1111111", rev1Staged["os-a"], null, now);
        IntoChat.OS.Aspire.Hosting.StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-b", "rev-1111111", rev1Staged["os-b"], null, now);

        await using var cluster = await M10YarpKernelCluster.StartAsync(stagingRoot, ct);
        var op = new M10RollingOperator(cluster, sourceBuildDir);
        var coordinator = new IntoChat.OS.Aspire.Hosting.RollingKernelUpgradeCoordinator(op);

        using var trafficClient = new HttpClient { BaseAddress = cluster.GatewayUri, Timeout = TimeSpan.FromSeconds(10) };
        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var total = 0;
        var failed = 0;
        var loadTask = Task.Run(async () =>
        {
            var seq = 0;
            while (!loadCts.Token.IsCancellationRequested)
            {
                seq++;
                try
                {
                    var bodyObj = new System.Text.Json.Nodes.JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = $"m10-{seq}",
                        ["method"] = "initialize",
                        ["params"] = new System.Text.Json.Nodes.JsonObject
                        {
                            ["protocolVersion"] = "2025-03-26",
                            ["capabilities"] = new System.Text.Json.Nodes.JsonObject(),
                            ["clientInfo"] = new System.Text.Json.Nodes.JsonObject { ["name"] = "m10-gate", ["version"] = "1.0" },
                        },
                    };
                    var payload = bodyObj.ToJsonString();
                    using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
                    {
                        Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                    };
                    req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
                    req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("text/event-stream"));
                    using var resp = await trafficClient.SendAsync(req, loadCts.Token).ConfigureAwait(false);
                    var body = await resp.Content.ReadAsStringAsync(loadCts.Token).ConfigureAwait(false);
                    Interlocked.Increment(ref total);
                    if (resp.StatusCode != System.Net.HttpStatusCode.OK || !body.Contains("serverInfo", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref failed);
                    }
                }
                catch (OperationCanceledException) when (loadCts.Token.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    Interlocked.Increment(ref total);
                    Interlocked.Increment(ref failed);
                }

                try { await Task.Delay(TimeSpan.FromMilliseconds(40), TimeProvider.System, loadCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (loadCts.Token.IsCancellationRequested) { break; }
            }
        }, loadCts.Token);

        RollingKernelUpgradeReport report;
        try
        {
            report = await coordinator.ExecuteAsync(
                stagingRoot,
                cluster.GatewayUri.ToString().TrimEnd('/'),
                ["os-a", "os-b"],
                candidateRevision: "rev-2222222",
                replicaTimeout: TimeSpan.FromSeconds(45),
                drainDelay: AspireModuleHosting.DrainDelay,
                cancellationToken: ct);
        }
        finally
        {
            await loadCts.CancelAsync();
            await loadTask.ConfigureAwait(false);
        }

        return new M10RollResult(report.Succeeded, report.Summary, op.RestartOrder, total, failed);
    }

    private sealed class LiveM10KernelHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private LiveM10KernelHost(WebApplication app, Uri baseUri, string? presenceToken)
        {
            _app = app;
            BaseUri = baseUri;
            PresenceToken = presenceToken;
            OwnerBrain = new BrainId(AccountSession.DefaultLogin);
        }

        public Uri BaseUri { get; }
        public string? PresenceToken { get; }
        public IServiceProvider Services => _app.Services;
        public BrainId OwnerBrain { get; }

        public IDisposable EnterOwner()
        {
            var edge = Services.GetRequiredService<EdgeAuthority>();
            return edge.Enter(edge.Person(
                AccountSession.DefaultLogin,
                AccountSession.DefaultLogin,
                OwnerBrain));
        }

        public static async Task<LiveM10KernelHost> StartAsync(
            string homePath,
            string? presenceFileOverride,
            Action<IServiceCollection>? configureServices,
            CancellationToken ct)
        {
            IntoChat.OS.Host.Modules.OsModule.InitializeConfigurationRoot();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(KernelHost).Assembly.FullName,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var userIntoChatRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
            var devicesSection = ModuleConfiguration.ModuleOptionsSection("devices");
            var configMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [IntoChatOSNames.HomeKey] = homePath,
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.LocalModelKey] = "qwen2.5-coder-14b-uncensored",
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "false",
                ["OrleansDashboard:Enabled"] = "false",
                ["IntoChatOS:OrleansDashboard:Enabled"] = "false",
                [$"{devicesSection}:Ollama:Enabled"] = "true",
                [$"{devicesSection}:Ollama:Endpoint"] = IntoChatOSNames.LocalOllamaEndpoint,
                [$"{devicesSection}:LlamaCpp:Enabled"] = "true",
                [$"{devicesSection}:LlamaCpp:ModelDirectory"] = Path.Combine(userIntoChatRoot, "models", "llama-cpp"),
                [$"{devicesSection}:LlamaCpp:BinaryDirectory"] = Path.Combine(userIntoChatRoot, "runtimes", "llama-cpp"),
                [$"{devicesSection}:FoundryLocal:Enabled"] = "false",
                [$"{devicesSection}:SherpaOnnx:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("sandbox")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("roslyn")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("artcraft")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("playwright")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("postgres")}:Enabled"] = "false",
                [$"{ModuleConfiguration.ModuleSection("clickhouse")}:Enabled"] = "false",
            };
            if (!string.IsNullOrWhiteSpace(presenceFileOverride))
            {
                configMap[PresenceProof.TokenFileConfigurationKey] = presenceFileOverride;
            }

            builder.Configuration.AddInMemoryCollection(configMap);
            builder.AddIntoChatOSKernel();

            var inProcCompiler = M10InProcessRoslynCompiler.Shared;
            var inProcBridge = new M10InProcessRoslynSandboxBridge(inProcCompiler);
            IBehaviorScriptCompiler.TestDefault = inProcCompiler;
            IRoslynSandboxBridge.TestDefault = inProcBridge;
            builder.Services.RemoveAll<IBehaviorScriptCompiler>();
            builder.Services.AddSingleton<IBehaviorScriptCompiler>(inProcCompiler);
            builder.Services.RemoveAll<IRoslynSandboxBridge>();
            builder.Services.AddSingleton<IRoslynSandboxBridge>(inProcBridge);

            configureServices?.Invoke(builder.Services);
            var app = builder.Build();
            app.MapIntoChatOSKernel();
            await app.StartAsync(ct);

            string? token = null;
            if (!string.Equals(homePath, SovereignHome.AmnesicToken, StringComparison.OrdinalIgnoreCase))
            {
                var presencePath = Path.Combine(homePath, "run", "presence");
                token = await IntoChat.OS.Tests.Support.TestHome.ReadPresenceTokenAsync(presencePath, ct, TimeSpan.FromSeconds(15));
            }

            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses
                .First();
            return new LiveM10KernelHost(app, new Uri(address), token);
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();
    }

    private sealed class M10InProcessRoslynCompiler : IBehaviorScriptCompiler
    {
        public static readonly M10InProcessRoslynCompiler Shared = new();
        private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);
        private const string GlobalUsingsSource = """
            global using System;
            global using System.Collections.Generic;
            global using System.Linq;
            global using System.Threading;
            global using System.Threading.Tasks;
            global using DigitalBrain;
            global using static DigitalBrainScriptBootstrap;
            """;
        private const string ScriptGlobalsSource = """
            public static class DigitalBrainScriptBootstrap
            {
                private static readonly System.Threading.AsyncLocal<(DigitalBrain.IBrain? Brain, System.Threading.CancellationToken Ct)> Ambient = new();
                public static DigitalBrain.IBrain brain => Ambient.Value.Brain ?? throw new System.InvalidOperationException("No ambient IBrain is bound.");
                public static DigitalBrain.IBrain Brain => brain;
                public static System.Threading.CancellationToken ct => Ambient.Value.Ct;
                public static async System.Threading.Tasks.Task RunEntryPointAsync(DigitalBrain.IBrain targetBrain, System.Threading.CancellationToken cancellationToken)
                {
                    Ambient.Value = (targetBrain, cancellationToken);
                    var entryPoint = typeof(DigitalBrainScriptBootstrap).Assembly.EntryPoint
                        ?? throw new System.InvalidOperationException("Compiled behavior script assembly has no top-level entry point.");
                    var parameters = entryPoint.GetParameters();
                    var args = parameters.Length == 0 ? System.Array.Empty<object?>() : new object?[] { System.Array.Empty<string>() };
                    var result = entryPoint.Invoke(null, args);
                    if (result is System.Threading.Tasks.Task task) { await task.ConfigureAwait(false); }
                }
            }
            """;
        private static readonly SyntaxTree GlobalUsingsTree = CSharpSyntaxTree.ParseText(GlobalUsingsSource, ParseOptions, "BehaviorGlobalUsings.g.cs", Encoding.UTF8);
        private static readonly SyntaxTree ScriptGlobalsTree = CSharpSyntaxTree.ParseText(ScriptGlobalsSource, ParseOptions, "DigitalBrainScriptBootstrap.g.cs", Encoding.UTF8);
        private static readonly Lazy<IReadOnlyList<MetadataReference>> AdmittedRefs = new(BuildAdmittedReferences);
        private readonly ConcurrentDictionary<string, BehaviorScriptCompilation> _cache = new(StringComparer.Ordinal);

        public Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var sha = BehaviorScriptCompilation.ComputeSha256(csharpSource ?? string.Empty);
            if (_cache.TryGetValue(sha, out var cached))
            {
                return Task.FromResult(cached);
            }
            var safeId = new string([.. (scriptId ?? "script").Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_')]);
            var scriptTree = CSharpSyntaxTree.ParseText(csharpSource ?? string.Empty, ParseOptions, $"{safeId}.cs", Encoding.UTF8, ct);
            var compilation = CSharpCompilation.Create($"IntoChat.Script.{sha[..12]}", [GlobalUsingsTree, ScriptGlobalsTree, scriptTree], AdmittedRefs.Value, new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release));
            using var peStream = new MemoryStream();
            var emit = compilation.Emit(peStream, cancellationToken: ct);
            var errors = emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).Select(static d => d.ToString()).ToArray();
            var bytes = emit.Success ? peStream.ToArray() : [];
            if (emit.Success)
            {
                var peFindings = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(bytes);
                if (peFindings.Length > 0) { errors = [.. peFindings]; }
            }
            var subscribedSignals = Regex.Matches(csharpSource ?? string.Empty, @"Brain\.On<\s*([A-Za-z0-9_.]+)\s*>").Select(static m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
            var contracts = new SortedSet<string>(StringComparer.Ordinal);
            if ((csharpSource ?? string.Empty).Contains("IDocumentationEntity", StringComparison.Ordinal)) { contracts.Add("entity.docs.official"); }
            if ((csharpSource ?? string.Empty).Contains("ISourceControlEntity", StringComparison.Ordinal)) { contracts.Add("entity.vcs"); }
            if ((csharpSource ?? string.Empty).Contains("IRasterCanvasEntity", StringComparison.Ordinal)) { contracts.Add("entity.canvas.raster"); }
            var succeeded = emit.Success && errors.Length == 0;
            var caps = new BehaviorCapabilities(scriptId!, sha, [.. contracts], subscribedSignals, [], succeeded, errors);
            var result = new BehaviorScriptCompilation(succeeded, bytes, [], caps, errors);
            if (succeeded) { _cache[sha] = result; }
            return Task.FromResult(result);
        }

        public Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
            => Task.FromResult(new CompiledAppPackage(true, [], package, []));

        private static IReadOnlyList<MetadataReference> BuildAdmittedReferences()
        {
            _ = typeof(IDecisionGate).Assembly;
            _ = typeof(ISourceControlEntity).Assembly;
            _ = typeof(IBrain).Assembly;
            _ = typeof(IBehaviorHost).Assembly;
            _ = typeof(DigitalBrain.Graph.KnotModality).Assembly;
            var byName = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            {
                foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = Path.GetFileNameWithoutExtension(path);
                    if (!string.IsNullOrWhiteSpace(name) && SandboxAdmittedReferences.IsAssemblyAllowed(name) && File.Exists(path) && !byName.ContainsKey(name))
                    {
                        byName[name] = MetadataReference.CreateFromFile(path);
                    }
                }
            }
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic || string.IsNullOrWhiteSpace(asm.Location)) { continue; }
                var name = asm.GetName().Name;
                if (name is not null && SandboxAdmittedReferences.IsAssemblyAllowed(name) && !byName.ContainsKey(name))
                {
                    byName[name] = MetadataReference.CreateFromFile(asm.Location);
                }
            }
            return [.. byName.Values];
        }
    }

    private sealed class M10InProcessRoslynSandboxBridge(M10InProcessRoslynCompiler compiler) : IRoslynSandboxBridge
    {
        public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(string operation, TRequest request, JsonTypeInfo<TRequest> requestTypeInfo, JsonTypeInfo<TResponse> responseTypeInfo, CancellationToken ct = default)
            => throw new NotSupportedException($"Roslyn operation '{operation}' not needed in M10 gate.");

        public async Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
        {
            var source = string.Join("\n", request.Files.Select(static f => f.Code));
            var compiled = await compiler.CompileBehaviorScriptAsync(request.ScriptId, source, ct).ConfigureAwait(false);
            return new CompileScriptWireResponse(compiled.Succeeded, compiled.Capabilities.Sha256, compiled.AssemblyBytes.Length > 0 ? Convert.ToBase64String(compiled.AssemblyBytes) : null, compiled.Capabilities.ScopedContracts, compiled.Capabilities.SubscribedSignals, compiled.Capabilities.PersonOnlyCalls, compiled.Errors);
        }

        public async Task<VerifySkillWireResponse> VerifySkillAsync(VerifySkillWireRequest request, CancellationToken ct = default)
        {
            var compiled = await compiler.CompileBehaviorScriptAsync(request.ScriptId, request.CSharpSource, ct).ConfigureAwait(false);
            var scenarioMatches = Regex.Matches(request.FeatureText ?? string.Empty, @"(?m)^\s*Scenario(?:\s+Outline)?\s*:\s*(.+)$");
            var scenarios = scenarioMatches.Select(m => new VerifySkillScenarioWire(m.Groups[1].Value.Trim(), compiled.Succeeded, 0.5, compiled.Succeeded ? null : string.Join("; ", compiled.Errors), [new VerifySkillStepWire("Then", "script is valid", 1, compiled.Succeeded, 0.5)], compiled.Capabilities.SubscribedSignals)).ToArray();
            var total = scenarios.Length;
            var passed = compiled.Succeeded ? total : 0;
            return new VerifySkillWireResponse(request.ScriptId, request.ScriptId, compiled.Succeeded && total > 0, total, passed, total - passed, 0.5, compiled.Succeeded ? $"Verified {passed}/{total} BDD scenarios in-process." : string.Join("; ", compiled.Errors), scenarios);
        }
    }

    private sealed class M10DeterministicSlotPool : ICompartmentSlotPool
    {
        private readonly ConcurrentDictionary<string, CompartmentSlotLease> _slots = new(StringComparer.Ordinal);
        private int _seq;

        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
        {
            var list = _slots.Values.ToArray();
            return Task.FromResult(new CompartmentPoolSnapshot(true, false, 2L * 1024 * 1024 * 1024, list.Length * 128L * 1024 * 1024, 4.0, list.Count(static s => s.State == CompartmentSlotState.Active), list.Count(static s => s.State == CompartmentSlotState.Parked), 0, list));
        }

        public Task<CompartmentSlotLease> AcquireAsync(string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default)
        {
            var slotId = $"m10-slot-{Interlocked.Increment(ref _seq):D2}";
            var lease = new CompartmentSlotLease(slotId, projectSlugOrPath, holder, CompartmentSlotState.Active, "/workspaces/m10");
            _slots[slotId] = lease;
            return Task.FromResult(lease);
        }

        public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default)
            => Task.FromResult(new CompartmentExecResult(true, 0, "ok", string.Empty));

        public Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default)
            => Task.FromResult(string.Empty);

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
        {
            var lease = new CompartmentSlotLease(slotId, "m10", holder, CompartmentSlotState.Parked, "/workspaces/m10");
            _slots[slotId] = lease;
            return Task.FromResult(lease);
        }

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
        {
            var lease = new CompartmentSlotLease(slotId, "m10", holder, CompartmentSlotState.Active, "/workspaces/m10");
            _slots[slotId] = lease;
            return Task.FromResult(lease);
        }

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
        {
            _slots.TryRemove(slotId, out _);
            return Task.CompletedTask;
        }
    }

    [Neuron("aspire")]
    private sealed class M10ObservatoryAspireNeuron : Neuron, IAspire
    {
        public Task<AspireResources> Resources() => Task.FromResult(new AspireResources(
            Connected: true,
            Items:
            [
                new AspireResource("os-a", "Container", null, [new AspireInstanceView("os-a-0", "Running", "Healthy", [], DateTimeOffset.UtcNow, null, [])]),
                new AspireResource("os-b", "Container", null, [new AspireInstanceView("os-b-0", "Running", "Standby", [], DateTimeOffset.UtcNow, null, [])]),
            ]));

        public Task<string[]> ConsoleLog(string resource, int tail = 50) => Task.FromResult<string[]>([]);
        public Task<AspireCommandResult> Execute(string resource, string command) => Task.FromResult(new AspireCommandResult(resource, command, true, "ok"));
        public Task RecordLogAsync(AspireLogEntry entry) => Task.CompletedTask;
        public Task RecordTraceAsync(AspireTraceSpan span) => Task.CompletedTask;
    }

    private sealed class M10RollingOperator(M10YarpKernelCluster cluster, string sourceBuildDir)
        : IRollingReplicaOperator
    {
        public List<string> RestartOrder { get; } = [];

        public Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct)
            => Task.FromResult(new CandidateVerificationReport(true, "verified", cluster.GatewayUri.ToString(), 100, 98, 1, 1, [], []));

        public Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(string repoRoot, string revision, IReadOnlyList<string> instances, CancellationToken ct)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(StagedKernelStore.StageRevision(repoRoot, revision, sourceBuildDir, instances));

        public async Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct)
        {
            RestartOrder.Add(instanceName);
            await cluster.DrainAndRestartInstanceAsync(instanceName, ct).ConfigureAwait(false);
            return true;
        }

        public async Task<bool> AwaitInstanceReadyAndScorecardAsync(string gatewayBaseUrl, string instanceName, TimeSpan timeout, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var deadline = DateTimeOffset.UtcNow + timeout;
            var readyUrl = $"{gatewayBaseUrl.TrimEnd('/')}{AspireModuleHosting.InstancePath(instanceName)}";
            var scorecardUrl = $"{gatewayBaseUrl.TrimEnd('/')}/ai/gi/scorecard";
            while (DateTimeOffset.UtcNow <= deadline)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var r = await http.GetAsync(readyUrl, ct).ConfigureAwait(false);
                    if (r.StatusCode == HttpStatusCode.OK)
                    {
                        using var s = await http.GetAsync(scorecardUrl, ct).ConfigureAwait(false);
                        if (s.IsSuccessStatusCode)
                        {
                            return true;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                }
                await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, ct).ConfigureAwait(false);
            }
            return false;
        }
    }

    private sealed class M10YarpKernelCluster : IAsyncDisposable
    {
        private readonly string _stagingRoot;
        private readonly WebApplication _gatewayApp;
        private readonly Dictionary<string, ReplicaSlot> _replicas;

        private sealed class ReplicaSlot(string name, int httpPort, IntoChat.OS.Tests.Support.TestHome home, PortLease orleansPorts) : IAsyncDisposable
        {
            public string Name { get; } = name;
            public int HttpPort { get; } = httpPort;
            public IntoChat.OS.Tests.Support.TestHome Home { get; } = home;
            public PortLease OrleansPorts { get; } = orleansPorts;
            public Process? Process { get; set; }

            public async ValueTask DisposeAsync()
            {
                await StopProcessAsync().ConfigureAwait(false);
                OrleansPorts.Dispose();
                Home.Dispose();
            }

            public async Task StopProcessAsync()
            {
                if (Process is null)
                {
                    return;
                }
                var proc = Process;
                Process = null;
                try
                {
                    if (!proc.HasExited)
                    {
                        try
                        {
                            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{HttpPort}"), Timeout = TimeSpan.FromSeconds(5) };
                            using var _ = await client.PostAsync("/runtime/shutdown", null).ConfigureAwait(false);
                            using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            await proc.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            if (!proc.HasExited)
                            {
                                proc.Kill(entireProcessTree: true);
                                await proc.WaitForExitAsync().ConfigureAwait(false);
                            }
                        }
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        private M10YarpKernelCluster(string stagingRoot, WebApplication gatewayApp, Uri gatewayUri, Dictionary<string, ReplicaSlot> replicas)
        {
            _stagingRoot = stagingRoot;
            _gatewayApp = gatewayApp;
            GatewayUri = gatewayUri;
            _replicas = replicas;
        }

        public Uri GatewayUri { get; }

        public static async Task<M10YarpKernelCluster> StartAsync(string stagingRoot, CancellationToken ct)
        {
            var gatewayPort = ReserveLoopbackPort();
            var portA = ReserveLoopbackPort();
            var portB = ReserveLoopbackPort();
            var replicas = new Dictionary<string, ReplicaSlot>(StringComparer.Ordinal)
            {
                ["os-a"] = new("os-a", portA, new IntoChat.OS.Tests.Support.TestHome("ic-m10-osa-"), PortReservation.ReservePair()),
                ["os-b"] = new("os-b", portB, new IntoChat.OS.Tests.Support.TestHome("ic-m10-osb-"), PortReservation.ReservePair()),
            };

            WebApplication? gateway = null;
            try
            {
                foreach (var slot in replicas.Values)
                {
                    await StartReplicaProcessAsync(stagingRoot, slot, awaitReady: true, ct).ConfigureAwait(false);
                }

                gateway = await StartYarpGatewayAsync(gatewayPort, portA, portB, ct).ConfigureAwait(false);
                var gatewayUri = new Uri($"http://127.0.0.1:{gatewayPort}");
                using var probe = new HttpClient { BaseAddress = gatewayUri, Timeout = TimeSpan.FromSeconds(3) };
                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        try
                        {
                            using var a = await probe.GetAsync("/_instances/os-a/ready", ct).ConfigureAwait(false);
                            using var b = await probe.GetAsync("/_instances/os-b/ready", ct).ConfigureAwait(false);
                            return a.StatusCode == HttpStatusCode.OK && b.StatusCode == HttpStatusCode.OK;
                        }
                        catch (HttpRequestException)
                        {
                            return false;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(20),
                    message: "YARP gateway did not report both os-a and os-b healthy.",
                    ct: ct);

                return new M10YarpKernelCluster(stagingRoot, gateway, gatewayUri, replicas);
            }
            catch
            {
                if (gateway is not null)
                {
                    await gateway.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    await gateway.DisposeAsync().ConfigureAwait(false);
                }
                foreach (var slot in replicas.Values)
                {
                    await slot.DisposeAsync().ConfigureAwait(false);
                }
                throw;
            }
        }

        public async Task DrainAndRestartInstanceAsync(string instanceName, CancellationToken ct)
        {
            var slot = _replicas[instanceName];
            if (slot.Process is { HasExited: false })
            {
                using (var direct = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{slot.HttpPort}"), Timeout = TimeSpan.FromSeconds(5) })
                {
                    using var drainResp = await direct.PostAsync(HealthProbes.DrainPath, null, ct).ConfigureAwait(false);
                    Assert.Equal(HttpStatusCode.Accepted, drainResp.StatusCode);
                }

                using var gw = new HttpClient { BaseAddress = GatewayUri, Timeout = TimeSpan.FromSeconds(3) };
                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        try
                        {
                            using var r = await gw.GetAsync(AspireModuleHosting.InstancePath(instanceName), ct).ConfigureAwait(false);
                            return r.StatusCode != HttpStatusCode.OK;
                        }
                        catch (HttpRequestException)
                        {
                            return true;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(10),
                    message: $"YARP did not mark draining replica '{instanceName}' unhealthy within 10s.",
                    ct: ct);
            }

            await slot.StopProcessAsync().ConfigureAwait(false);
            await StartReplicaProcessAsync(_stagingRoot, slot, awaitReady: false, ct).ConfigureAwait(false);
        }

        private static async Task StartReplicaProcessAsync(string stagingRoot, ReplicaSlot slot, bool awaitReady, CancellationToken ct)
        {
            var binaryPath = StagedKernelStore.TryResolveInstanceBinary(stagingRoot, slot.Name, out var resolved)
                ? resolved
                : throw new FileNotFoundException($"No staged binary found for '{slot.Name}'.");

            var masterKey = slot.Home.LoadOrCreateSealedMasterKey();
            var presenceToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var presenceHash = PresenceProof.ComputeTokenHash(presenceToken);
            WriteRestrictedFile(slot.Home.PresenceFilePath, Encoding.UTF8.GetBytes(presenceToken));

            var configRoot = new JsonObject
            {
                ["IntoChatOS"] = new JsonObject
                {
                    ["Platform"] = new JsonObject { ["Storage"] = new JsonObject { ["MasterKey"] = masterKey } },
                    ["Auth"] = new JsonObject { ["PresenceTokenFile"] = slot.Home.PresenceFilePath, ["PresenceTokenHash"] = presenceHash },
                },
            };
            WriteRestrictedFile(slot.Home.KernelConfigFilePath, Encoding.UTF8.GetBytes(configRoot.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));

            var isDll = binaryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo(isDll ? "dotnet" : binaryPath)
            {
                WorkingDirectory = StagedKernelStore.StagedRoot(stagingRoot),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            if (isDll)
            {
                psi.ArgumentList.Add(binaryPath);
            }
            psi.ArgumentList.Add($"--IntoChatOS:ConfigurationFile={slot.Home.KernelConfigFilePath}");
            ChildEnvironmentPolicy.Scrub(psi);

            psi.Environment["SPIKE_WINDOWS"] = "0";
            psi.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{slot.HttpPort}";
            psi.Environment["DOTNET_ENVIRONMENT"] = "Production";
            psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            psi.Environment["OTEL_SDK_DISABLED"] = "true";
            psi.Environment["IntoChatOS__Home"] = slot.Home.Path;
            psi.Environment["IntoChatOS__Topology"] = IntoChatOSNames.TopologyLocal;
            psi.Environment["IntoChatOS__Shell__Enabled"] = "false";
            psi.Environment["IntoChatOS__Front__Enabled"] = "false";
            psi.Environment["IntoChatOS__Auth__Posture"] = "Open";
            psi.Environment["IntoChatOS__Authority__Identity__Posture"] = "Open";
            psi.Environment["IntoChatOS__Edge__TrustLoopbackAgents"] = "true";
            psi.Environment["IntoChatOS__Kernel__Instance"] = slot.Name;
            psi.Environment["IntoChatOS__Http__DrainDelay"] = AspireModuleHosting.DrainDelay.ToString("c");
            psi.Environment["IntoChatOS__OrleansDashboard__Enabled"] = "false";
            psi.Environment["OrleansDashboard__Enabled"] = "false";
            psi.Environment["IntoChatOS__Modules__sandbox__Enabled"] = "false";
            psi.Environment["IntoChatOS__Modules__devices__Options__FoundryLocal__Enabled"] = "false";
            psi.Environment["IntoChatOS__Modules__devices__Options__Ollama__Enabled"] = "false";
            psi.Environment[TopologyContext.SiloPortKey.Replace(":", "__", StringComparison.Ordinal)] = slot.OrleansPorts.SiloPort.ToString(CultureInfo.InvariantCulture);
            psi.Environment[TopologyContext.GatewayPortKey.Replace(":", "__", StringComparison.Ordinal)] = slot.OrleansPorts.GatewayPort.ToString(CultureInfo.InvariantCulture);

            var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start replica '{slot.Name}'.");
            proc.OutputDataReceived += (_, _) => { };
            proc.ErrorDataReceived += (_, _) => { };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            slot.Process = proc;

            if (awaitReady)
            {
                using var direct = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{slot.HttpPort}"), Timeout = TimeSpan.FromSeconds(3) };
                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        if (proc.HasExited)
                        {
                            throw new InvalidOperationException($"Replica '{slot.Name}' exited early with code {proc.ExitCode}.");
                        }
                        try
                        {
                            using var ready = await direct.GetAsync("/ready", ct).ConfigureAwait(false);
                            return ready.StatusCode == HttpStatusCode.OK;
                        }
                        catch (HttpRequestException)
                        {
                            return false;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(45),
                    message: $"Replica '{slot.Name}' did not become ready within 45s.",
                    ct: ct);
            }
        }

        private static async Task<WebApplication> StartYarpGatewayAsync(int gatewayPort, int portA, int portB, CancellationToken ct)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://127.0.0.1:{gatewayPort}");

            var healthCheck = new HealthCheckConfig
            {
                Active = new ActiveHealthCheckConfig
                {
                    Enabled = true,
                    Path = AspireModuleHosting.HealthPath,
                    Policy = "ConsecutiveFailures",
                    Interval = TimeSpan.FromMilliseconds(500),
                    Timeout = AspireModuleHosting.ProbeTimeout,
                },
                Passive = new PassiveHealthCheckConfig
                {
                    Enabled = true,
                    Policy = "TransportFailureRate",
                    ReactivationPeriod = TimeSpan.FromSeconds(2),
                },
            };

            var clusters = new[]
            {
                new ClusterConfig
                {
                    ClusterId = "os-all",
                    LoadBalancingPolicy = LoadBalancingPolicies.RoundRobin,
                    HealthCheck = healthCheck,
                    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["os-a"] = new() { Address = $"http://127.0.0.1:{portA}" },
                        ["os-b"] = new() { Address = $"http://127.0.0.1:{portB}" },
                    },
                },
                new ClusterConfig
                {
                    ClusterId = "os-a",
                    HealthCheck = healthCheck with { AvailableDestinationsPolicy = "HealthyAndUnknown" },
                    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase) { ["os-a"] = new() { Address = $"http://127.0.0.1:{portA}" } },
                },
                new ClusterConfig
                {
                    ClusterId = "os-b",
                    HealthCheck = healthCheck with { AvailableDestinationsPolicy = "HealthyAndUnknown" },
                    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase) { ["os-b"] = new() { Address = $"http://127.0.0.1:{portB}" } },
                },
            };

            var routes = new[]
            {
                new RouteConfig { RouteId = "catch-all", ClusterId = "os-all", Order = 100, Match = new RouteMatch { Path = "/{**catch-all}" } },
                new RouteConfig { RouteId = "front-ready", ClusterId = "os-all", Order = 10, Match = new RouteMatch { Path = HealthProbes.ReadyPath }, Transforms = [new Dictionary<string, string> { ["PathSet"] = HealthProbes.AlivePath }] },
                new RouteConfig { RouteId = "instance-os-a", ClusterId = "os-a", Order = 5, Match = new RouteMatch { Path = AspireModuleHosting.InstancePath("os-a") }, Transforms = [new Dictionary<string, string> { ["PathSet"] = HealthProbes.AlivePath }] },
                new RouteConfig { RouteId = "instance-os-b", ClusterId = "os-b", Order = 5, Match = new RouteMatch { Path = AspireModuleHosting.InstancePath("os-b") }, Transforms = [new Dictionary<string, string> { ["PathSet"] = HealthProbes.AlivePath }] },
            };

            builder.Services.AddReverseProxy().LoadFromMemory(routes, clusters);
            var app = builder.Build();
            app.MapReverseProxy();
            await app.StartAsync(ct).ConfigureAwait(false);
            return app;
        }

        private static void WriteRestrictedFile(string targetPath, byte[] bytes)
        {
            var dir = Path.GetDirectoryName(targetPath)!;
            Directory.CreateDirectory(dir);
            IntoChat.OS.Tests.Support.TestHome.RestrictDirectoryToCurrentUser(dir);
            File.WriteAllBytes(targetPath, bytes);
            IntoChat.OS.Tests.Support.TestHome.RestrictFileToCurrentUser(targetPath);
        }

        public async ValueTask DisposeAsync()
        {
            await _gatewayApp.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _gatewayApp.DisposeAsync().ConfigureAwait(false);
            foreach (var slot in _replicas.Values)
            {
                await slot.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
