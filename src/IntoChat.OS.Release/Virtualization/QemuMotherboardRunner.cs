using System.Globalization;
using System.Text.RegularExpressions;
using IntoChat.OS.Host.Boot;

namespace IntoChat.OS.Release.Virtualization;

public sealed record QemuVmSpec(
    string OsImagePath,
    string? InternalNvmeQcow2Path,
    string OvmfCodePath,
    string EnrolledOvmfVarsPath,
    string SwtpmStateDirectory,
    bool Headless,
    int MemoryMiB = 8192,
    int Vcpus = 4,
    SovereignBootMode BootMode = SovereignBootMode.Ephemeral,
    string? VfioGpuPassthroughBdf = null,
    string? QmpSocketPath = null,
    string? TelemetrySerialLogPath = null,
    string Architecture = "x86_64");

public static partial class QemuMotherboardRunner
{
    [GeneratedRegex(@"^(?:[0-9a-fA-F]{4}:)?[0-9a-fA-F]{2}:[0-9a-fA-F]{2}\.[0-7]$", RegexOptions.CultureInvariant)]
    private static partial Regex PciBdfPattern();

    public static string DetectHostAcceleratorFlag()
        => OperatingSystem.IsLinux() ? (File.Exists("/dev/kvm") ? "kvm" : "tcg")
            : OperatingSystem.IsWindows() ? "whpx,kernel-irqchip=off"
            : OperatingSystem.IsMacOS() ? "hvf"
            : "tcg";

    public static string ResolveQemuBinary(string architecture)
        => architecture.Equals("arm64", StringComparison.OrdinalIgnoreCase)
            || architecture.Equals("aarch64", StringComparison.OrdinalIgnoreCase)
            || architecture.Equals("linux-arm64", StringComparison.OrdinalIgnoreCase)
            ? "qemu-system-aarch64"
            : "qemu-system-x86_64";

    public static void ValidateVfioPassthroughPreflight(string pciBdf, string sysBusPciDevicesRoot = "/sys/bus/pci/devices")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pciBdf);
        var normalized = pciBdf.Trim();
        if (!PciBdfPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid PCIe BDF '{pciBdf}'. Expected format '0000:01:00.0' or '01:00.0'.", nameof(pciBdf));
        }

        var fullBdf = NormalizeBdf(normalized);
        var devDir = Path.Combine(sysBusPciDevicesRoot, OperatingSystem.IsWindows() ? fullBdf.Replace(':', '_') : fullBdf);
        if (!Directory.Exists(devDir))
        {
            throw new InvalidOperationException($"PCIe device '{fullBdf}' was not found under '{sysBusPciDevicesRoot}'.");
        }

        EnsureNotBootVga(fullBdf, devDir);
        EnsureBoundToVfio(fullBdf, devDir);
        if (!Directory.Exists(Path.Combine(devDir, "iommu_group")) && !File.Exists(Path.Combine(devDir, "iommu_group")))
        {
            throw new InvalidOperationException($"PCIe GPU '{fullBdf}' has no active IOMMU group (enable intel_iommu=on / amd_iommu=on).");
        }
    }

    public static IReadOnlyList<string> BuildQemuArguments(
        QemuVmSpec spec,
        string swtpmSocketPath,
        string? acceleratorOverride = null,
        string? sysBusPciDevicesRootForVfioCheck = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.OsImagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.OvmfCodePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.EnrolledOvmfVarsPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(swtpmSocketPath);

        if (!string.IsNullOrWhiteSpace(spec.VfioGpuPassthroughBdf))
        {
            ValidateVfioPassthroughPreflight(spec.VfioGpuPassthroughBdf, sysBusPciDevicesRootForVfioCheck ?? "/sys/bus/pci/devices");
        }

        var isArm64 = ResolveQemuBinary(spec.Architecture) == "qemu-system-aarch64";
        var args = BuildCoreMachineArgs(spec, swtpmSocketPath, acceleratorOverride, isArm64);
        AppendStorageAndDisplayArgs(args, spec, isArm64);
        AppendOptionalDeviceArgs(args, spec);
        return args;
    }

    private static string NormalizeBdf(string bdf)
        => bdf.Count(static c => c == ':') == 1 ? $"0000:{bdf}" : bdf;

    private static void EnsureNotBootVga(string fullBdf, string devDir)
    {
        var bootVgaPath = Path.Combine(devDir, "boot_vga");
        if (File.Exists(bootVgaPath) && File.ReadAllText(bootVgaPath).Trim() == "1")
        {
            throw new InvalidOperationException($"SAFETY REFUSAL: PCIe GPU '{fullBdf}' is the host's primary boot_vga console adapter. Only secondary GPUs may be passed through.");
        }
    }

    private static void EnsureBoundToVfio(string fullBdf, string devDir)
    {
        var driverBindingFile = Path.Combine(devDir, "driver_name");
        var driverLink = Path.Combine(devDir, "driver");
        string? boundDriver = null;
        if (File.Exists(driverBindingFile)) { boundDriver = File.ReadAllText(driverBindingFile).Trim(); }
        else if (Directory.Exists(driverLink))
        {
            var di = new DirectoryInfo(driverLink);
            boundDriver = Path.GetFileName(di.LinkTarget ?? di.FullName);
        }

        if (!string.Equals(boundDriver, "vfio-pci", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"PCIe GPU '{fullBdf}' is bound to '{boundDriver ?? "unbound"}' instead of 'vfio-pci'. Bind the secondary GPU to vfio-pci before using --gpu-passthrough.");
        }
    }

    private static List<string> BuildCoreMachineArgs(QemuVmSpec spec, string swtpmSocketPath, string? acceleratorOverride, bool isArm64)
    {
        var inv = CultureInfo.InvariantCulture;
        var accel = isArm64 && !OperatingSystem.IsMacOS() ? (acceleratorOverride ?? "tcg") : (acceleratorOverride ?? DetectHostAcceleratorFlag());
        var args = new List<string>
        {
            "-machine", isArm64 ? $"virt,gic-version=3,accel={accel}" : $"q35,smm=on,accel={accel}",
            "-cpu", !isArm64 && accel == "kvm" ? "host" : "max",
            "-smp", spec.Vcpus.ToString(inv),
            "-m", spec.MemoryMiB.ToString(inv),
        };
        if (!isArm64) { args.AddRange(["-global", "driver=cfi.pflash01,property=secure,value=on"]); }

        args.AddRange([
            "-drive", $"if=pflash,format=raw,unit=0,file={spec.OvmfCodePath},readonly=on",
            "-drive", $"if=pflash,format=raw,unit=1,file={spec.EnrolledOvmfVarsPath}",
            "-chardev", $"socket,id=chrtpm,path={swtpmSocketPath}",
            "-tpmdev", "emulator,id=tpm0,chardev=chrtpm",
            "-device", isArm64 ? "tpm-tis-device,tpmdev=tpm0" : "tpm-tis,tpmdev=tpm0",
            "-device", "i6300esb", "-watchdog-action", "reset",
            "-device", "qemu-xhci,id=xhci0",
            "-drive", $"if=none,id=usbstick0,format=raw,file={spec.OsImagePath}",
            "-device", "usb-storage,bus=xhci0.0,drive=usbstick0,id=usb-boot-drive,bootindex=1",
            "-netdev", "user,id=wan0,restrict=off", "-device", "virtio-net-pci,netdev=wan0",
        ]);
        return args;
    }

    private static void AppendStorageAndDisplayArgs(List<string> args, QemuVmSpec spec, bool isArm64)
    {
        if (!string.IsNullOrWhiteSpace(spec.InternalNvmeQcow2Path))
        {
            args.AddRange(["-drive", $"if=none,id=nvme0,format=qcow2,file={spec.InternalNvmeQcow2Path}", "-device", "nvme,drive=nvme0,serial=INTOCHAT-NVME-0001,bootindex=2"]);
        }

        if (spec.Headless)
        {
            args.AddRange(["-display", "none", "-device", isArm64 ? "virtio-gpu-pci,xres=390,yres=844" : "virtio-gpu-pci"]);
            return;
        }

        args.AddRange(["-device", isArm64 ? "virtio-gpu-gl-pci,xres=390,yres=844" : "virtio-gpu-gl-pci", "-device", "virtio-keyboard-pci", "-device", "virtio-tablet-pci"]);
    }

    private static void AppendOptionalDeviceArgs(List<string> args, QemuVmSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(spec.VfioGpuPassthroughBdf))
        {
            args.AddRange(["-device", $"vfio-pci,host={NormalizeBdf(spec.VfioGpuPassthroughBdf)},multifunction=on,x-vga=off"]);
        }

        if (!string.IsNullOrWhiteSpace(spec.QmpSocketPath))
        {
            args.AddRange(["-qmp", $"unix:{spec.QmpSocketPath},server=on,wait=off"]);
        }

        if (!string.IsNullOrWhiteSpace(spec.TelemetrySerialLogPath))
        {
            args.AddRange(["-device", "virtio-serial-pci", "-chardev", $"file,id=chrtap,path={spec.TelemetrySerialLogPath}", "-device", "virtserialport,chardev=chrtap,name=org.intochat.telemetry"]);
        }
    }
}
