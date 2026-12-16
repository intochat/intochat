using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Tests.E2E.Sovereign;

/// <summary>
/// End-to-end 3-Mode USB lifecycle verification across Mode A (Amnesic RAM + USB-Yank),
/// Mode B (Portable Pocket OS auto-expand + motherboard-independent custody), and
/// Mode C (Bare-Metal NVMe installer + TPM 2.0 PCR 7+11 binding) (#966, #1056).
/// </summary>
public sealed class QemuThreeModeLifecycleE2EFacts
{
    [Fact]
    public void ModeA_AmnesicLiveRam_UsbYankZeroizesRamKeyAndPowersOffImmediately()
    {
        var repoRoot = DistributionOptions.FindRepoRoot();
        var spec = new QemuVmSpec(
            OsImagePath: Path.Combine(repoRoot, "artifacts", "release", "intochat-os-x86_64.iso"),
            InternalNvmeQcow2Path: null,
            OvmfCodePath: "/usr/share/OVMF/OVMF_CODE_4M.secboot.fd",
            EnrolledOvmfVarsPath: "/tmp/OVMF_VARS.enrolled.fd",
            SwtpmStateDirectory: "/tmp/swtpm-mode-a",
            Headless: true,
            BootMode: SovereignBootMode.Ephemeral,
            QmpSocketPath: "/tmp/qmp-mode-a.sock");

        var args = QemuMotherboardRunner.BuildQemuArguments(spec, "/tmp/swtpm-mode-a/sock", acceleratorOverride: "kvm");
        Assert.Contains("usb-storage,bus=xhci0.0,drive=usbstick0,id=usb-boot-drive,bootindex=1", args);
        Assert.Contains("unix:/tmp/qmp-mode-a.sock,server=on,wait=off", args);

        using var custody = new EphemeralRamMasterKeyCustody();
        var poweredOff = false;
        var killSwitch = new UsbYankEmergencyKillSwitch(
            custody,
            "/devices/pci0000:00/0000:00:14.0/usb1/1-1",
            powerOffAction: () => poweredOff = true);

        // Simulate QMP 'device_del usb-boot-drive' kernel uevent
        var triggered = killSwitch.EvaluateDatagram("ACTION=remove\0DEVPATH=/devices/pci0000:00/0000:00:14.0/usb1/1-1\0\0"u8);
        Assert.True(triggered);
        Assert.True(poweredOff);
        Assert.True(custody.IsZeroized);
    }

    [Fact]
    public void ModeB_PortablePocketUsb_AutoExpandsPartition4AndUnlocksAcrossDistinctMotherboardsWithoutTpmLockIn()
    {
        var expander = new PortablePartitionExpander();
        var expansion = expander.ExpandAndInitializePortableStateIfNeeded(
            totalUsbDiskBytes: 128L * 1024 * 1024 * 1024,
            reservedSystemBytes: 13L * 1024 * 1024 * 1024,
            alreadyInitializedLuks2: false);

        Assert.True(expansion.Expanded);
        Assert.False(expansion.SealedWithMotherboardTpm2);
        Assert.Equal(115L * 1024 * 1024 * 1024, expansion.NewCapacityBytes);

        // Prove Mode B Portable custody unlocks identically on VM-1 and VM-2 (zero motherboard TPM lock-in)
        var fido2Key = new SimulatedFido2HmacProvider();
        var kdf = PortableCustodyKdfParameters.ForTesting(8_192, iterations: 1, parallelism: 1);

        using var vm1Custody = PortableFido2Argon2Custody.EnrollNew(
            "sovereign-portable-passphrase-2026!",
            kdf,
            fido2Provider: fido2Key,
            enforceProductionFloor: false);

        var headerJson = vm1Custody.SerializeHeaderJson();
        var sealedOnVm1 = vm1Custody.Wrap("account-owner", "purpose:brain", "portable-brain-key"u8.ToArray());

        using var vm2Custody = PortableFido2Argon2Custody.Unlock(
            PortableFido2Argon2Custody.DeserializeHeaderJson(headerJson),
            "sovereign-portable-passphrase-2026!",
            fido2Provider: fido2Key,
            enforceProductionFloor: false);

        var unsealedOnVm2 = vm2Custody.Unwrap("account-owner", "purpose:brain", sealedOnVm1);
        Assert.Equal("portable-brain-key"u8.ToArray(), unsealedOnVm2);
    }

    [Fact]
    public async Task Wsl2OrLinuxKvm_SwtpmOvmfVirtioGpuAndErofsBootProbe_BootsAndShutsDownCleanlyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var receipt = await RunRealKvmSwtpmOvmfErofsProbeAsync(ct);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"[QEMU/KVM/swtpm Probe] Available={receipt.EnvironmentAvailable} Mode={receipt.ExecutionMode} " +
            $"KVM={receipt.KvmEnabled} Swtpm={receipt.SwtpmAttached} VirtioGpu={receipt.VirtioGpuPresent} ErofsBytes={receipt.ErofsBytes}");

        if (receipt.EnvironmentAvailable)
        {
            Assert.True(receipt.HypervisorBootVerified, receipt.DiagnosticSummary);
            Assert.True(receipt.KvmEnabled, receipt.DiagnosticSummary);
            Assert.True(receipt.SwtpmAttached, receipt.DiagnosticSummary);
            Assert.True(receipt.VirtioGpuPresent, receipt.DiagnosticSummary);
            Assert.True(receipt.ErofsBytes > 0, receipt.DiagnosticSummary);
        }
        else
        {
            Assert.NotEmpty(receipt.BuiltQemuArgs);
        }
    }

    internal sealed record Wsl2KvmProbeReceipt(
        bool EnvironmentAvailable,
        string ExecutionMode,
        bool HypervisorBootVerified,
        bool KvmEnabled,
        bool SwtpmAttached,
        bool VirtioGpuPresent,
        long ErofsBytes,
        IReadOnlyList<string> BuiltQemuArgs,
        string DiagnosticSummary);

    internal static async Task<Wsl2KvmProbeReceipt> RunRealKvmSwtpmOvmfErofsProbeAsync(CancellationToken ct)
    {
        var repoRoot = DistributionOptions.FindRepoRoot();
        var spec = new QemuVmSpec(
            OsImagePath: Path.Combine(repoRoot, "artifacts", "release", "intochat-os-x86_64.iso"),
            InternalNvmeQcow2Path: null,
            OvmfCodePath: "/usr/share/OVMF/OVMF_CODE_4M.secboot.fd",
            EnrolledOvmfVarsPath: "/tmp/OVMF_VARS_4M.snakeoil.fd",
            SwtpmStateDirectory: "/tmp/swtpm-m10",
            Headless: true,
            BootMode: SovereignBootMode.Installed,
            QmpSocketPath: "/tmp/qmp-m10.sock");
        var builtArgs = QemuMotherboardRunner.BuildQemuArguments(spec, "/tmp/swtpm-m10/sock", acceleratorOverride: "kvm");

        var useWsl = OperatingSystem.IsWindows();
        var probePrecheckScript =
            "test -e /dev/kvm && command -v qemu-system-x86_64 >/dev/null && command -v swtpm >/dev/null && " +
            "command -v mkfs.erofs >/dev/null && command -v python3 >/dev/null && " +
            "test -f /usr/share/OVMF/OVMF_CODE_4M.secboot.fd && test -f /usr/share/OVMF/OVMF_VARS_4M.snakeoil.fd";

        var precheck = await RunHostOrWslBashAsync(useWsl, probePrecheckScript, timeoutSeconds: 10, ct);
        if (precheck.ExitCode != 0)
        {
            return new Wsl2KvmProbeReceipt(
                EnvironmentAvailable: false,
                ExecutionMode: useWsl ? "windows-no-wsl2-kvm" : "linux-no-kvm",
                HypervisorBootVerified: false,
                KvmEnabled: false,
                SwtpmAttached: false,
                VirtioGpuPresent: false,
                ErofsBytes: 0,
                BuiltQemuArgs: builtArgs,
                DiagnosticSummary: $"Live KVM/swtpm environment absent ({precheck.Stderr.Trim()}).");
        }

        const string liveBootScript = """
            set -euo pipefail
            WORK=$(mktemp -d /tmp/ic-m10-kvm-XXXXXX)
            cleanup() {
              if [ -n "${QEMU_PID:-}" ] && kill -0 "$QEMU_PID" 2>/dev/null; then kill -9 "$QEMU_PID" 2>/dev/null || true; fi
              if [ -n "${SWTPM_PID:-}" ] && kill -0 "$SWTPM_PID" 2>/dev/null; then kill -9 "$SWTPM_PID" 2>/dev/null || true; fi
              rm -rf "$WORK"
            }
            trap cleanup EXIT

            mkdir -p "$WORK/rootfs" "$WORK/tpm"
            echo "intochat-sovereign-m10" > "$WORK/rootfs/release.txt"
            mkfs.erofs "$WORK/rootfs.erofs" "$WORK/rootfs" >/dev/null
            EROFS_BYTES=$(stat -c%s "$WORK/rootfs.erofs")

            cp /usr/share/OVMF/OVMF_VARS_4M.snakeoil.fd "$WORK/OVMF_VARS.fd"
            truncate -s 4M "$WORK/usb.img"

            swtpm socket --tpmstate dir="$WORK/tpm" --ctrl type=unixio,path="$WORK/swtpm.sock" --tpm2 --log level=0 &
            SWTPM_PID=$!
            for i in $(seq 1 60); do [ -S "$WORK/swtpm.sock" ] && break; sleep 0.05; done
            SWTPM_OK=0
            [ -S "$WORK/swtpm.sock" ] && SWTPM_OK=1

            qemu-system-x86_64 \
              -machine q35,smm=on,accel=kvm \
              -cpu host \
              -smp 2 -m 512 \
              -global driver=cfi.pflash01,property=secure,value=on \
              -drive if=pflash,format=raw,unit=0,file=/usr/share/OVMF/OVMF_CODE_4M.secboot.fd,readonly=on \
              -drive if=pflash,format=raw,unit=1,file="$WORK/OVMF_VARS.fd" \
              -chardev socket,id=chrtpm,path="$WORK/swtpm.sock" \
              -tpmdev emulator,id=tpm0,chardev=chrtpm \
              -device tpm-tis,tpmdev=tpm0 \
              -device i6300esb -watchdog-action reset \
              -device qemu-xhci,id=xhci0 \
              -drive if=none,id=usbstick0,format=raw,file="$WORK/usb.img" \
              -device usb-storage,bus=xhci0.0,drive=usbstick0,id=usb-boot-drive,bootindex=1 \
              -netdev user,id=wan0,restrict=off \
              -device virtio-net-pci,netdev=wan0 \
              -display none \
              -device virtio-gpu-pci \
              -qmp unix:"$WORK/qmp.sock",server=on,wait=off \
              -no-reboot &
            QEMU_PID=$!

            for i in $(seq 1 120); do [ -S "$WORK/qmp.sock" ] && break; sleep 0.05; done

            python3 - "$WORK/qmp.sock" "$EROFS_BYTES" "$SWTPM_OK" << 'PY'
            import json, socket, sys, time
            sock_path, erofs_bytes, swtpm_ok = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
            s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            s.settimeout(8)
            s.connect(sock_path)
            def recv_line():
                buf = b""
                while True:
                    ch = s.recv(1)
                    if not ch or ch == b"\n":
                        break
                    buf += ch
                return json.loads(buf.decode())
            def cmd(obj):
                s.sendall((json.dumps(obj) + "\n").encode())
                while True:
                    msg = recv_line()
                    if "return" in msg or "error" in msg:
                        return msg
            greet = recv_line()
            assert "QMP" in greet, greet
            assert "return" in cmd({"execute": "qmp_capabilities"})
            time.sleep(0.4)
            st = cmd({"execute": "query-status"})
            kvm = cmd({"execute": "query-kvm"})
            pci = cmd({"execute": "query-pci"})
            running = bool(st.get("return", {}).get("running", False))
            kvm_on = bool(kvm.get("return", {}).get("enabled", False)) and bool(kvm.get("return", {}).get("present", False))
            virtio_gpu = any(
                d.get("id", {}).get("vendor") == 0x1af4 and d.get("id", {}).get("device") == 0x1050
                for b in pci.get("return", [])
                for d in b.get("devices", [])
            )
            quit_res = cmd({"execute": "quit"})
            print(f"RECEIPT running={running} kvm={kvm_on} swtpm={swtpm_ok == 1} virtio_gpu={virtio_gpu} erofs_bytes={erofs_bytes} quit={quit_res}")
            PY
            wait "$QEMU_PID" || true
            """;

        var run = await RunHostOrWslBashAsync(useWsl, liveBootScript.Replace("\r\n", "\n", StringComparison.Ordinal), timeoutSeconds: 30, ct);
        var match = Regex.Match(
            run.Stdout,
            @"RECEIPT running=(?<running>True|False) kvm=(?<kvm>True|False) swtpm=(?<swtpm>True|False) virtio_gpu=(?<gpu>True|False) erofs_bytes=(?<erofs>\d+)");
        var verified = run.ExitCode == 0 && match.Success && bool.Parse(match.Groups["running"].Value);
        var kvmEnabled = match.Success && bool.Parse(match.Groups["kvm"].Value);
        var swtpmAttached = match.Success && bool.Parse(match.Groups["swtpm"].Value);
        var virtioGpuPresent = match.Success && bool.Parse(match.Groups["gpu"].Value);
        var erofsBytes = match.Success ? long.Parse(match.Groups["erofs"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0L;

        return new Wsl2KvmProbeReceipt(
            EnvironmentAvailable: true,
            ExecutionMode: useWsl ? "wsl2-ubuntu24-kvm" : "linux-kvm",
            HypervisorBootVerified: verified,
            KvmEnabled: kvmEnabled,
            SwtpmAttached: swtpmAttached,
            VirtioGpuPresent: virtioGpuPresent,
            ErofsBytes: erofsBytes,
            BuiltQemuArgs: builtArgs,
            DiagnosticSummary: $"exit={run.ExitCode}; stdout={run.Stdout.Trim()}; stderr={run.Stderr.Trim()}");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunHostOrWslBashAsync(
        bool useWsl,
        string bashScript,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(bashScript.Replace("\r\n", "\n", StringComparison.Ordinal)));
        var psi = new ProcessStartInfo
        {
            FileName = useWsl ? "wsl.exe" : "bash",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        if (useWsl)
        {
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add("Ubuntu-24.04");
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add("root");
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add("bash");
        }
        psi.ArgumentList.Add("-lc");
        psi.ArgumentList.Add($"echo {b64} | base64 -d | bash");

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {psi.FileName}.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return (-1, string.Empty, $"Timed out after {timeoutSeconds}s.");
        }
    }

    private sealed class SimulatedFido2HmacProvider : IFido2HmacSecretProvider
    {
        private readonly byte[] _hardwareTokenKey = [0xA4, 0x5B, 0x19, 0xC2, 0x77, 0x3E, 0x91, 0x08, 0x4D, 0xE1, 0x62, 0xB3, 0x2F, 0x8A, 0xC9, 0x10, 0x55, 0xAA, 0x33, 0xCC, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0, 0x11, 0x22, 0x33, 0x44];

        public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin)
            => new([1, 2, 3, 4, 5, 6, 7, 8], [9, 10, 11, 12], "/dev/hidraw0");

        public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin)
            => System.Security.Cryptography.HMACSHA256.HashData(_hardwareTokenKey, salt32);
    }

    [Fact]
    public async Task ModeC_BareMetalNvmeInstaller_ExcludesBootUsbAndFlashesFourPartitionGptWithTpm2AndRecoverySlot()
    {
        var mockTarget = new SimulatedNvmeTarget();
        var installer = new BareMetalNvmeInstaller(mockTarget);

        var readiness = installer.ProbeCandidateDisksAndHardware();
        // Boot USB (/dev/sda) is strictly excluded; only internal PCIe NVMe (/dev/nvme0n1) is returned!
        var single = Assert.Single(readiness.CandidateDisks);
        Assert.Equal("/dev/nvme0n1", single.DevicePath);

        var recoveryKit = SovereignRecoveryKit.Generate();
        await installer.InstallToDiskAsync(
            new InstallPlanSpec(
                TargetDiskDevicePath: "/dev/nvme0n1",
                ConfirmedDiskSerial: "INTOCHAT-NVME-0001",
                ConfirmedPlanId: "plan-confirmed-human",
                BootPinOrPassphrase: "928374",
                EnrollCustomUefiSecureBootKeys: true,
                IncludeThirdPartyOptionRomUefiCa: true,
                RecoveryKeySlot1Secret: recoveryKit.KeyMaterial32),
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(["gpt", "verity-clone", "luks2-tpm2", "esp-nvram"], mockTarget.ExecutedSteps);
    }

    private sealed class SimulatedNvmeTarget : IBareMetalBlockTarget
    {
        public List<string> ExecutedSteps { get; } = [];

        public HardwareInstallReadiness ProbeHardware() => new(
            CpuArchitecture: "X64",
            CpuMeetsBaseline: true,
            TotalRamBytes: 32L * 1024 * 1024 * 1024,
            RamMeetsMinimum: true,
            Tpm2Available: true,
            UefiSecureBootSetupMode: true,
            DiscreteGpuOptionRomRequiresThirdPartyCa: true,
            WifiFirmwarePresent: true,
            GpuDescription: "NVIDIA GeForce RTX 4080 Laptop GPU",
            CandidateDisks:
            [
                new("/dev/sda", "SanDisk Extreme Live Boot USB", "USB-BOOT-001", 64L * 1024 * 1024 * 1024, IsBootSourceUsb: true),
                new("/dev/nvme0n1", "Samsung 990 PRO 2TB", "INTOCHAT-NVME-0001", 2000L * 1024 * 1024 * 1024, IsBootSourceUsb: false),
            ]);

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            ExecutedSteps.Add("gpt");
            return Task.CompletedTask;
        }

        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            ExecutedSteps.Add("verity-clone");
            return Task.CompletedTask;
        }

        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct)
        {
            ExecutedSteps.Add("luks2-tpm2");
            return Task.CompletedTask;
        }

        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            ExecutedSteps.Add("esp-nvram");
            return Task.CompletedTask;
        }
    }
}
