using System.Globalization;
using System.Text.RegularExpressions;
using IntoChat.OS.Host.Boot;

namespace IntoChat.OS.Aspire.Hosting.Virtualization;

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

/// <summary>
/// Cross-platform QEMU virtual motherboard runner (KVM on Linux / WHPX on Windows / HVF on macOS) with
/// enrolled <c>OVMF</c> UEFI Secure Boot PK/KEK/db, <c>swtpm</c> TPM 2.0, PCIe NVMe, <c>i6300esb</c> hardware watchdog,
/// <c>virtio-gpu-gl</c>, and VFIO PCIe secondary-RTX GPU passthrough preflight guards (#964, #970).
/// </summary>
public static partial class QemuMotherboardRunner
{
    [GeneratedRegex(@"^(?:[0-9a-fA-F]{4}:)?[0-9a-fA-F]{2}:[0-9a-fA-F]{2}\.[0-7]$", RegexOptions.CultureInvariant)]
    private static partial Regex PciBdfPattern();

    public static string DetectHostAcceleratorFlag()
    {
        if (OperatingSystem.IsLinux())
        {
            return File.Exists("/dev/kvm") ? "kvm" : "tcg";
        }

        if (OperatingSystem.IsWindows())
        {
            return "whpx,kernel-irqchip=off";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "hvf";
        }

        return "tcg";
    }

    /// <summary>
    /// Validates IOMMU isolation and <c>vfio-pci</c> driver binding before attaching <c>-device vfio-pci,host=&lt;bdf&gt;</c>
    /// so <c>boot-vm --gpu-passthrough</c> never detaches the developer's active primary console GPU (#970).
    /// </summary>
    public static void ValidateVfioPassthroughPreflight(
        string pciBdf,
        string sysBusPciDevicesRoot = "/sys/bus/pci/devices")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pciBdf);
        var normalized = pciBdf.Trim();
        if (!PciBdfPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid PCIe BDF '{pciBdf}'. Expected format '0000:01:00.0' or '01:00.0'.", nameof(pciBdf));
        }

        var fullBdf = normalized.Count(static c => c == ':') == 1 ? $"0000:{normalized}" : normalized;
        var safeDirName = OperatingSystem.IsWindows() ? fullBdf.Replace(':', '_') : fullBdf;
        var devDir = Path.Combine(sysBusPciDevicesRoot, safeDirName);
        if (!Directory.Exists(devDir))
        {
            throw new InvalidOperationException($"PCIe device '{fullBdf}' was not found under '{sysBusPciDevicesRoot}'.");
        }

        // 1. Refuse primary active boot_vga == 1 console GPU!
        var bootVgaPath = Path.Combine(devDir, "boot_vga");
        if (File.Exists(bootVgaPath) && File.ReadAllText(bootVgaPath).Trim() == "1")
        {
            throw new InvalidOperationException(
                $"SAFETY REFUSAL: PCIe GPU '{fullBdf}' is the host's primary boot_vga console adapter. Only secondary GPUs may be passed through.");
        }

        // 2. Require vfio-pci driver binding (refuse nvidia / nouveau / amdgpu host binding)
        var driverBindingFile = Path.Combine(devDir, "driver_name");
        var driverLink = Path.Combine(devDir, "driver");
        string? boundDriver = null;
        if (File.Exists(driverBindingFile))
        {
            boundDriver = File.ReadAllText(driverBindingFile).Trim();
        }
        else if (Directory.Exists(driverLink))
        {
            var di = new DirectoryInfo(driverLink);
            boundDriver = Path.GetFileName(di.LinkTarget ?? di.FullName);
        }

        if (!string.Equals(boundDriver, "vfio-pci", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"PCIe GPU '{fullBdf}' is bound to '{boundDriver ?? "unbound"}' instead of 'vfio-pci'. Bind the secondary GPU to vfio-pci before using --gpu-passthrough.");
        }

        // 3. Require IOMMU group presence
        var iommuMarker = Path.Combine(devDir, "iommu_group");
        if (!Directory.Exists(iommuMarker) && !File.Exists(iommuMarker))
        {
            throw new InvalidOperationException(
                $"PCIe GPU '{fullBdf}' has no active IOMMU group (enable intel_iommu=on / amd_iommu=on).");
        }
    }

    public static string ResolveQemuBinary(string architecture)
        => string.Equals(architecture, "arm64", StringComparison.OrdinalIgnoreCase)
            || string.Equals(architecture, "aarch64", StringComparison.OrdinalIgnoreCase)
            || string.Equals(architecture, "linux-arm64", StringComparison.OrdinalIgnoreCase)
            ? "qemu-system-aarch64"
            : "qemu-system-x86_64";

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
            ValidateVfioPassthroughPreflight(
                spec.VfioGpuPassthroughBdf,
                sysBusPciDevicesRootForVfioCheck ?? "/sys/bus/pci/devices");
        }

        var isArm64 = ResolveQemuBinary(spec.Architecture) == "qemu-system-aarch64";
        var inv = CultureInfo.InvariantCulture;
        var accel = isArm64 && !OperatingSystem.IsMacOS()
            ? (acceleratorOverride ?? "tcg")
            : (acceleratorOverride ?? DetectHostAcceleratorFlag());
        var cpuModel = !isArm64 && accel == "kvm" ? "host" : "max";
        var machineSpec = isArm64 ? $"virt,gic-version=3,accel={accel}" : $"q35,smm=on,accel={accel}";
        var tpmDevice = isArm64 ? "tpm-tis-device,tpmdev=tpm0" : "tpm-tis,tpmdev=tpm0";

        var args = new List<string>
        {
            "-machine", machineSpec,
            "-cpu", cpuModel,
            "-smp", spec.Vcpus.ToString(inv),
            "-m", spec.MemoryMiB.ToString(inv),
        };

        if (!isArm64)
        {
            args.Add("-global");
            args.Add("driver=cfi.pflash01,property=secure,value=on");
        }

        args.AddRange([
            "-drive", $"if=pflash,format=raw,unit=0,file={spec.OvmfCodePath},readonly=on",
            "-drive", $"if=pflash,format=raw,unit=1,file={spec.EnrolledOvmfVarsPath}",
            // Hardware TPM 2.0 via swtpm socket
            "-chardev", $"socket,id=chrtpm,path={swtpmSocketPath}",
            "-tpmdev", "emulator,id=tpm0,chardev=chrtpm",
            "-device", tpmDevice,
            // Hardware 30s watchdog (resets into fallback Slot A on hang)
            "-device", "i6300esb",
            "-watchdog-action", "reset",
            // Removable USB 3.0 boot medium (supports QMP device_del USB-yank test!)
            "-device", "qemu-xhci,id=xhci0",
            "-drive", $"if=none,id=usbstick0,format=raw,file={spec.OsImagePath}",
            "-device", "usb-storage,bus=xhci0.0,drive=usbstick0,id=usb-boot-drive,bootindex=1",
            // Locked-down user NAT with ZERO hostfwd inbound TCP rules
            "-netdev", "user,id=wan0,restrict=off",
            "-device", "virtio-net-pci,netdev=wan0",
        ]);

        if (!string.IsNullOrWhiteSpace(spec.InternalNvmeQcow2Path))
        {
            args.Add("-drive");
            args.Add($"if=none,id=nvme0,format=qcow2,file={spec.InternalNvmeQcow2Path}");
            args.Add("-device");
            args.Add("nvme,drive=nvme0,serial=INTOCHAT-NVME-0001,bootindex=2");
        }

        if (spec.Headless)
        {
            args.Add("-display");
            args.Add("none");
            args.Add("-device");
            args.Add(isArm64 ? "virtio-gpu-pci,xres=390,yres=844" : "virtio-gpu-pci");
        }
        else
        {
            args.Add("-device");
            args.Add(isArm64 ? "virtio-gpu-gl-pci,xres=390,yres=844" : "virtio-gpu-gl-pci");
            args.Add("-device");
            args.Add("virtio-keyboard-pci");
            args.Add("-device");
            args.Add("virtio-tablet-pci");
        }

        if (!string.IsNullOrWhiteSpace(spec.VfioGpuPassthroughBdf))
        {
            var fullBdf = spec.VfioGpuPassthroughBdf.Count(static c => c == ':') == 1
                ? $"0000:{spec.VfioGpuPassthroughBdf}"
                : spec.VfioGpuPassthroughBdf;
            args.Add("-device");
            args.Add($"vfio-pci,host={fullBdf},multifunction=on,x-vga=off");
        }

        if (!string.IsNullOrWhiteSpace(spec.QmpSocketPath))
        {
            args.Add("-qmp");
            args.Add($"unix:{spec.QmpSocketPath},server=on,wait=off");
        }

        if (!string.IsNullOrWhiteSpace(spec.TelemetrySerialLogPath))
        {
            args.Add("-device");
            args.Add("virtio-serial-pci");
            args.Add("-chardev");
            args.Add($"file,id=chrtap,path={spec.TelemetrySerialLogPath}");
            args.Add("-device");
            args.Add("virtserialport,chardev=chrtap,name=org.intochat.telemetry");
        }

        return args;
    }
}
