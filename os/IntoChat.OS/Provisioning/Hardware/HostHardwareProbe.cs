using System.Runtime.InteropServices;
using IntoChat.Host.Devices;
using IntoChat.Sdk.AI;

namespace IntoChat.Provisioning;

public sealed unsafe class HostHardwareProbe : IHardwareProbe
{
    private readonly Lazy<Hardware> _cached = new(Detect, LazyThreadSafetyMode.ExecutionAndPublication);

    public Hardware Read() => _cached.Value;

    public static bool HasNvidiaGpu() => TryReadNvmlVramBytes() > 0;

    private static Hardware Detect()
    {
        var ram = Math.Max(0L, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            return new Hardware(ram, ram, [Accelerator.Cpu, Accelerator.Metal]);
        }

        var vram = TryReadNvmlVramBytes();
        Accelerator[] accelerators = vram > 0
            ? [Accelerator.Cpu, Accelerator.Cuda]
            : [Accelerator.Cpu];

        return new Hardware(ram, vram, accelerators);
    }

    private static long TryReadNvmlVramBytes()
    {
        var libName = OperatingSystem.IsWindows() ? "nvml.dll" : "libnvidia-ml.so.1";
        if (!NativeLibrary.TryLoad(libName, out var lib)) { return 0; }
        try { return QueryNvmlTotalVram(lib); }
        finally { NativeLibrary.Free(lib); }
    }

    private static long QueryNvmlTotalVram(nint lib)
    {
        if (!NativeLibrary.TryGetExport(lib, "nvmlInit_v2", out var initPtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlShutdown", out var shutdownPtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetHandleByIndex_v2", out var getHandlePtr)
            || !NativeLibrary.TryGetExport(lib, "nvmlDeviceGetMemoryInfo", out var getMemPtr))
        {
            return 0;
        }

        var init = (delegate* unmanaged[Cdecl]<int>)initPtr;
        var shutdown = (delegate* unmanaged[Cdecl]<int>)shutdownPtr;
        if (init() != 0) { return 0; }
        try
        {
            var getHandle = (delegate* unmanaged[Cdecl]<uint, nint*, int>)getHandlePtr;
            var getMem = (delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int>)getMemPtr;
            nint device = 0;
            NvmlMemory mem = default;
            return getHandle(0, &device) == 0 && device != 0 && getMem(device, &mem) == 0 ? (long)mem.Total : 0;
        }
        finally { _ = shutdown(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }
}
