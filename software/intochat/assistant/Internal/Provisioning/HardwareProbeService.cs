using System.Runtime.InteropServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal sealed class HardwareProbeService
{
    private const long GiB = 1024L * 1024L * 1024L;

    public HardwareCapabilityProfile Probe(string? modelCacheDir = null)
    {
        var ramBytes = Math.Max(8L * GiB, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        var freeDiskBytes = ResolveFreeDiskBytes(modelCacheDir);
        var accelerators = DetectAccelerators();
        var vramBytes = EstimateVramBytes(accelerators);
        var tier = (int)HardwareTierSelector.SelectTier(
            new HardwareCapabilityProfile(ramBytes, vramBytes, freeDiskBytes, accelerators));

        return new HardwareCapabilityProfile(
            ramBytes,
            vramBytes,
            freeDiskBytes,
            accelerators,
            RecommendedTier: tier,
            IsOnBattery: false);
    }

    private static Accelerator[] DetectAccelerators()
    {
        if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return [Accelerator.Metal, Accelerator.Cpu];
        }

        if (OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return [Accelerator.Npu, Accelerator.DirectML, Accelerator.Cpu];
        }

        return [Accelerator.Cpu];
    }

    private static long EstimateVramBytes(Accelerator[] accelerators)
        => accelerators.Contains(Accelerator.Cuda) ? 16L * GiB : 0L;

    private static long ResolveFreeDiskBytes(string? path)
    {
        try
        {
            var probePath = string.IsNullOrWhiteSpace(path)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : path;
            var root = Path.GetPathRoot(Path.GetFullPath(probePath));
            if (!string.IsNullOrWhiteSpace(root))
            {
                return new DriveInfo(root).AvailableFreeSpace;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return 64L * GiB;
    }
}
