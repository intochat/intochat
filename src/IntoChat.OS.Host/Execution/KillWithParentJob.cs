using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal static partial class KillWithParentJob
{
    private static readonly Lazy<IntPtr> Job = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Assign(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (!AssignProcessToJobObject(Job.Value, process.Handle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "AssignProcessToJobObject failed.");
        }
    }

    public static bool Holds(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return IsProcessInJob(process.Handle, Job.Value, out var inJob) && inJob;
    }

    private static IntPtr Create()
    {
        var job = WindowsConfinementNative.CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) { throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObjectW failed."); }
        var size = Marshal.SizeOf<WindowsConfinementNative.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var limits = new WindowsConfinementNative.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            limits.BasicLimitInformation.LimitFlags = WindowsConfinementNative.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            Marshal.StructureToPtr(limits, buffer, fDeleteOld: false);
            WindowsConfinementNative.CheckWin32(
                WindowsConfinementNative.SetInformationJobObject(job, WindowsConfinementNative.JobObjectExtendedLimitInformation, buffer, size),
                "SetInformationJobObject(KillOnJobClose)");
            return job;
        }
        catch { _ = WindowsConfinementNative.CloseHandle(job); throw; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(
        IntPtr process,
        IntPtr job,
        [MarshalAs(UnmanagedType.Bool)] out bool result);
}
