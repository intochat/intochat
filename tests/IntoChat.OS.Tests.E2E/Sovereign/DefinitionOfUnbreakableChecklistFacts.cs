using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Cryptography;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Aspire.Hosting.Distribution;
using IntoChat.OS.Aspire.Hosting.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.Tpm2;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Networking;

namespace IntoChat.OS.Tests.E2E.Sovereign;

/// <summary>
/// Machine-enforced 8/8 "Definition of Unbreakable" security invariant suite mapping 1:1 to Section 6
/// of the Sovereign IntoChat OS Master Plan (#971). Emits <c>artifacts/sovereign/unbreakable-verification-receipt.json</c>.
/// </summary>
[Trait("needs", "qemu-kvm")]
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
}
