using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Contracts.Platform;
using IntoChat.OS.Host.Boot;

namespace IntoChat.SystemLifecycle.Domain;

public sealed class LinuxBareMetalBlockTarget(
    IPrivilegedToolRunner? toolRunner = null,
    IMountSyscall? mountSyscall = null,
    Func<HostBootPosture>? postureProbe = null,
    string repartDefinitionsDir = "/usr/lib/intochat/repart.d",
    string byPartLabelDir = "/dev/disk/by-partlabel",
    string liveBootSourceRoot = "/run/intochat/live") : IBareMetalBlockTarget
{
    private readonly IPrivilegedToolRunner _runner = toolRunner ?? LinuxProcessToolRunner.Instance;
    private readonly IMountSyscall _mount = mountSyscall ?? PosixOrFailClosedMountSyscall.Instance;
    private readonly Func<HostBootPosture> _postureProbe = postureProbe ?? HostBootAttestationProbe.ProbeCurrentHost;

    public HardwareInstallReadiness ProbeHardware()
        => BareMetalNvmeInstaller.ProbeDefaultHostHardware();

    public async Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct)
    {
        EnsureInstallerMode(targetDiskDevicePath);
        await RunCheckedAsync(
            "/usr/bin/systemd-repart",
            ["--definitions=" + repartDefinitionsDir, "--empty=force", "--dry-run=no", "--no-pager", targetDiskDevicePath],
            stdin: null,
            ct).ConfigureAwait(false);
        await SettleUdevIfAvailableAsync(ct).ConfigureAwait(false);
    }

    public async Task AllocateDualBootPartitionsInFreeSpaceAsync(string targetDiskDevicePath, CancellationToken ct)
    {
        EnsureInstallerMode(targetDiskDevicePath);
        var coexistDefsDir = Path.Combine(Path.GetTempPath(), $"intochat-repart-coexist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(coexistDefsDir);
        try
        {
            StageCoexistenceRepartConfigs(repartDefinitionsDir, coexistDefsDir);
            await RunCheckedAsync(
                "/usr/bin/systemd-repart",
                ["--definitions=" + coexistDefsDir, "--empty=refuse", "--dry-run=no", "--no-pager", targetDiskDevicePath],
                stdin: null,
                ct).ConfigureAwait(false);
            await SettleUdevIfAvailableAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(coexistDefsDir)) { Directory.Delete(coexistDefsDir, recursive: true); }
        }
    }

    public async Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct)
    {
        EnsureInstallerMode(targetDiskDevicePath);
        var sourceErofs = ResolveLiveSlotASourcePath();
        var targetSlotAPath = ResolveTargetPartitionPath(targetDiskDevicePath, InactiveSlotBlockWriter.SlotALabel, fallbackPartNumber: 2);
        var expectedVerity = _postureProbe().ActiveDmVerityRootHash;

        var payload = await File.ReadAllBytesAsync(sourceErofs, ct).ConfigureAwait(false);
        var actualVerity = DmVerityHashCalculator.ComputeRootHash(payload);
        if (!string.IsNullOrWhiteSpace(expectedVerity) && !string.Equals(actualVerity, expectedVerity, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Live OS-A dm-verity root mismatch before NVMe clone (expected {expectedVerity}, got {actualVerity}).");
        }

        await WriteAndVerifyBlockDeviceAsync(targetSlotAPath, payload, actualVerity, ct).ConfigureAwait(false);
    }

    public async Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(
        string targetDiskDevicePath,
        string bootPinOrPassphrase,
        ReadOnlyMemory<byte> recoveryKey32,
        CancellationToken ct)
    {
        EnsureInstallerMode(targetDiskDevicePath);
        var statePartPath = ResolveTargetPartitionPath(targetDiskDevicePath, InactiveSlotBlockWriter.StatePartitionLabel, fallbackPartNumber: 4);
        var pinBytes = Encoding.UTF8.GetBytes(bootPinOrPassphrase);
        try
        {
            await RunCheckedAsync(
                "/usr/sbin/cryptsetup",
                ["luksFormat", "--type", "luks2", "--cipher", "aes-xts-plain64", "--key-size", "512", "--hash", "sha256", "--pbkdf", "argon2id", "--label", InactiveSlotBlockWriter.StatePartitionLabel, "--batch-mode", "--key-file", "-", statePartPath],
                pinBytes,
                ct).ConfigureAwait(false);
            await EnrollRecoverySlotAndTpm2Async(statePartPath, pinBytes, recoveryKey32, ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
        }
    }

    public async Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct)
    {
        EnsureInstallerMode(targetDiskDevicePath);
        var espPartPath = ResolveTargetPartitionPath(targetDiskDevicePath, "INTOCHAT-ESP", fallbackPartNumber: 1);
        var mountDir = Path.Combine(Path.GetTempPath(), $"intochat-esp-mnt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(mountDir);
        var rc = _mount.Mount(espPartPath, mountDir, "vfat", InactiveSlotBlockWriter.MsNoExec | InactiveSlotBlockWriter.MsNoSuid | InactiveSlotBlockWriter.MsNoDev, null, out var errno);
        if (rc != 0) { throw new InvalidOperationException($"Failed to mount target ESP '{espPartPath}' at '{mountDir}' (errno={errno})."); }

        try
        {
            await StageBootloaderAndInstalledUkiAsync(mountDir, ct).ConfigureAwait(false);
        }
        finally
        {
            if (OperatingSystem.IsLinux()) { _ = await _runner.RunAsync(new PrivilegedToolInvocation("/usr/bin/umount", [mountDir]), ct).ConfigureAwait(false); }
            if (Directory.Exists(mountDir)) { Directory.Delete(mountDir, recursive: true); }
        }
    }

    private async Task EnrollRecoverySlotAndTpm2Async(string statePartPath, byte[] pinBytes, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct)
    {
        var keyFile = Path.Combine("/run", $"ic-rec-{Guid.NewGuid():N}.key");
        var passFile = Path.Combine("/run", $"ic-pin-{Guid.NewGuid():N}.key");
        var dir = Directory.Exists("/run") ? "/run" : Path.GetTempPath();
        keyFile = Path.Combine(dir, Path.GetFileName(keyFile));
        passFile = Path.Combine(dir, Path.GetFileName(passFile));
        try
        {
            await File.WriteAllBytesAsync(passFile, pinBytes, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(keyFile, recoveryKey32.ToArray(), ct).ConfigureAwait(false);
            await RunCheckedAsync("/usr/sbin/cryptsetup", ["luksAddKey", "--key-slot", "1", "--key-file", passFile, "--batch-mode", statePartPath, keyFile], null, ct).ConfigureAwait(false);

            if (File.Exists("/dev/tpmrm0") && File.Exists("/usr/bin/systemd-cryptenroll"))
            {
                await RunCheckedAsync("/usr/bin/systemd-cryptenroll", ["--tpm2-device=auto", "--tpm2-pcrs=7+11", "--unlock-key-file=" + passFile, statePartPath], null, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            ScrubAndDeleteTempKeyFile(passFile);
            ScrubAndDeleteTempKeyFile(keyFile);
        }
    }

    private async Task StageBootloaderAndInstalledUkiAsync(string mountDir, CancellationToken ct)
    {
        var linuxEfiDir = Path.Combine(mountDir, "EFI", "Linux");
        var loaderDir = Path.Combine(mountDir, "loader");
        Directory.CreateDirectory(linuxEfiDir);
        Directory.CreateDirectory(loaderDir);

        var arch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        var sourceUki = ResolveLiveUkiSourcePath(arch);
        File.Copy(sourceUki, Path.Combine(linuxEfiDir, "intochat-a.efi"), overwrite: true);

        if (!File.Exists(Path.Combine(loaderDir, "loader.conf")))
        {
            await File.WriteAllTextAsync(Path.Combine(loaderDir, "loader.conf"), "default intochat-a.conf\ntimeout 0\neditor no\n", ct).ConfigureAwait(false);
        }

        if (File.Exists("/usr/bin/bootctl"))
        {
            await RunCheckedAsync("/usr/bin/bootctl", ["install", "--esp-path=" + mountDir], null, ct).ConfigureAwait(false);
        }
    }

    private void EnsureInstallerMode(string targetDiskDevicePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDiskDevicePath);
        var mode = _postureProbe().BootMode;
        if (mode != SovereignBootMode.Installer)
        {
            throw new PlatformNotSupportedException($"Raw NVMe installation on '{targetDiskDevicePath}' is strictly restricted to SovereignBootMode.Installer (current={mode}).");
        }
    }

    private static void StageCoexistenceRepartConfigs(string sourceDir, string targetDir)
    {
        if (!Directory.Exists(sourceDir)) { throw new DirectoryNotFoundException($"Missing systemd-repart definitions directory '{sourceDir}'."); }
        foreach (var conf in Directory.GetFiles(sourceDir, "*.conf"))
        {
            var name = Path.GetFileName(conf);
            if (name.StartsWith("10-esp", StringComparison.OrdinalIgnoreCase)) { continue; }
            File.Copy(conf, Path.Combine(targetDir, name), overwrite: true);
        }
    }

    private string ResolveTargetPartitionPath(string diskPath, string partLabel, int fallbackPartNumber)
    {
        var byLabel = Path.Combine(byPartLabelDir, partLabel);
        if (File.Exists(byLabel)) { return byLabel; }
        var sep = char.IsAsciiDigit(diskPath[^1]) ? "p" : string.Empty;
        return $"{diskPath}{sep}{fallbackPartNumber}";
    }

    private string ResolveLiveSlotASourcePath()
    {
        string[] candidates = [Path.Combine(liveBootSourceRoot, "rootfs.erofs"), Path.Combine(byPartLabelDir, InactiveSlotBlockWriter.SlotALabel)];
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"Live OS-A EROFS image not found under '{liveBootSourceRoot}'.");
    }

    private string ResolveLiveUkiSourcePath(string arch)
    {
        string[] candidates = [Path.Combine(liveBootSourceRoot, $"intochat-a-{arch}.efi"), Path.Combine(liveBootSourceRoot, "intochat-a.efi"), "/boot/EFI/Linux/intochat-a.efi"];
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"Signed Sovereign UKI not found under '{liveBootSourceRoot}'.");
    }

    private static async Task WriteAndVerifyBlockDeviceAsync(string targetPath, byte[] payload, string expectedVerity, CancellationToken ct)
    {
        await File.WriteAllBytesAsync(targetPath, payload, ct).ConfigureAwait(false);
        var readBack = await File.ReadAllBytesAsync(targetPath, ct).ConfigureAwait(false);
        var actualVerity = DmVerityHashCalculator.ComputeRootHash(readBack.AsSpan(0, payload.Length));
        if (!string.Equals(actualVerity, expectedVerity, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Cloned OS-A dm-verity verification failed on '{targetPath}' (expected {expectedVerity}, got {actualVerity}).");
        }
    }

    private async Task SettleUdevIfAvailableAsync(CancellationToken ct)
    {
        if (File.Exists("/usr/bin/udevadm"))
        {
            _ = await _runner.RunAsync(new PrivilegedToolInvocation("/usr/bin/udevadm", ["settle", "--timeout=10"]), ct).ConfigureAwait(false);
        }
    }

    private async Task RunCheckedAsync(string exe, IReadOnlyList<string> args, byte[]? stdin, CancellationToken ct)
    {
        var (code, _, stderr) = await _runner.RunAsync(new PrivilegedToolInvocation(exe, args, stdin), ct).ConfigureAwait(false);
        if (code != 0)
        {
            throw new InvalidOperationException($"Tool '{Path.GetFileName(exe)}' exited with code {code}: {stderr.Trim()}");
        }
    }

    private static void ScrubAndDeleteTempKeyFile(string path)
    {
        if (!File.Exists(path)) { return; }
        var len = (int)Math.Min(new FileInfo(path).Length, 4096);
        if (len > 0) { File.WriteAllBytes(path, new byte[len]); }
        File.Delete(path);
    }
}
