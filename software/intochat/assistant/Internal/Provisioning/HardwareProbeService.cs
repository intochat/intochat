using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal sealed class HardwareProbeService(TimeProvider? clock = null)
{
    private const long GiB = 1024L * 1024L * 1024L;
    private static readonly TimeSpan GpuProbeCacheTtl = TimeSpan.FromMinutes(2);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private (DateTimeOffset CapturedUtc, Accelerator[] Accelerators, long VramBytes)? _cachedGpu;

    public HardwareCapabilityProfile Probe(string? modelCacheDir = null)
    {
        var ramBytes = Math.Max(8L * GiB, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        var freeDiskBytes = ResolveFreeDiskBytes(modelCacheDir);
        var (accelerators, vramBytes) = DetectAcceleratorsAndVram();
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

    private (Accelerator[] Accelerators, long VramBytes) DetectAcceleratorsAndVram()
    {
        if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return ([Accelerator.Metal, Accelerator.Cpu], 0L);
        }

        if (OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return ([Accelerator.Npu, Accelerator.DirectML, Accelerator.Cpu], 0L);
        }

        var now = _clock.GetUtcNow();
        if (_cachedGpu is { } hit && now - hit.CapturedUtc < GpuProbeCacheTtl)
        {
            return (hit.Accelerators, hit.VramBytes);
        }

        var nvidiaVram = TryProbeNvidiaVramBytes();
        (Accelerator[] Accelerators, long VramBytes) result = nvidiaVram > 0
            ? ([Accelerator.Cuda, Accelerator.Cpu], nvidiaVram)
            : ([Accelerator.Cpu], 0L);

        _cachedGpu = (now, result.Accelerators, result.VramBytes);
        return result;
    }

    private static long TryProbeNvidiaVramBytes()
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "--query-gpu=memory.total --format=csv,noheader,nounits",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };

            if (!proc.Start())
            {
                return 0L;
            }

            if (!proc.WaitForExit(1000))
            {
                try { proc.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                return 0L;
            }

            if (proc.ExitCode != 0)
            {
                return 0L;
            }

            var output = proc.StandardOutput.ReadToEnd();
            long maxMiB = 0;
            foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (long.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mib) && mib > maxMiB)
                {
                    maxMiB = mib;
                }
            }

            return maxMiB * 1024L * 1024L;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return 0L;
        }
    }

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
