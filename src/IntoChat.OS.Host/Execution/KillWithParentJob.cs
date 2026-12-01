using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntoChat.OS.Host.Execution;

// One Win32 job object per host process, with KILL_ON_JOB_CLOSE: a child assigned to it dies with this process however this
// process ends (a crash, Task Manager, a debugger stopping it), because Windows closes the job's last handle then. Used for
// long-lived children that must never outlive the host, such as a tunnel.
[SupportedOSPlatform("windows")]
internal static class KillWithParentJob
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

    // Whether the process runs in this host's kill-with-parent job (facts).
    public static bool Holds(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return IsProcessInJob(process.Handle, Job.Value, out var inJob) && inJob;
    }

    private static IntPtr Create()
    {
        var job = WindowsAppContainerRunner.Native.CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) { throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObjectW failed."); }
        var size = Marshal.SizeOf<WindowsAppContainerRunner.Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var limits = new WindowsAppContainerRunner.Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            limits.BasicLimitInformation.LimitFlags = WindowsAppContainerRunner.Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            Marshal.StructureToPtr(limits, buffer, fDeleteOld: false);
            WindowsAppContainerRunner.Native.CheckWin32(
                WindowsAppContainerRunner.Native.SetInformationJobObject(job, WindowsAppContainerRunner.Native.JobObjectExtendedLimitInformation, buffer, size),
                "SetInformationJobObject(KillOnJobClose)");
            return job;
        }
        catch
        {
            _ = WindowsAppContainerRunner.Native.CloseHandle(job);
            throw;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessInJob(IntPtr process, IntPtr job, [MarshalAs(UnmanagedType.Bool)] out bool result);
}
