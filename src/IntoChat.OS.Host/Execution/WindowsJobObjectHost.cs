// os-only: Win32 Job Object + IOCP lifecycle, limit enforcement, and Paper 19 terminate-and-drain host.
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Native = IntoChat.OS.Host.Execution.WindowsAppContainerRunner.Native;

namespace IntoChat.OS.Host.Execution;

internal readonly record struct WindowsJobLimitSummary(
    uint LimitFlags,
    uint ActiveProcessLimit,
    ulong JobMemoryLimitBytes,
    uint UiRestrictionFlags);

/// <summary>
/// Owns a configured Win32 Job Object (<c>KILL_ON_JOB_CLOSE</c>, active process cap, memory cap, <c>0xFF</c> UI
/// restrictions) and its associated I/O Completion Port for deterministic Paper 19 terminate-and-drain teardown.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsJobObjectHost : IDisposable
{
    private readonly Lock _lock = new();
    private IntPtr _job;
    private IntPtr _iocp;
    private int _disposed;

    private WindowsJobObjectHost(IntPtr job, IntPtr iocp)
    {
        _job = job;
        _iocp = iocp;
    }

    public IntPtr JobHandle
    {
        get
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || _job == IntPtr.Zero, this);
                return _job;
            }
        }
    }

    public static WindowsJobLimitSummary ComputeLimits(ConfinementSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var maxProcesses = spec.MaxProcesses > 0 ? (uint)spec.MaxProcesses : 16u;
        var maxMemoryBytes = spec.MaxMemoryBytes > 0 ? (ulong)spec.MaxMemoryBytes : 1024UL * 1024UL * 1024UL;
        var limitFlags =
            Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            | Native.JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION
            | Native.JOB_OBJECT_LIMIT_ACTIVE_PROCESS
            | Native.JOB_OBJECT_LIMIT_JOB_MEMORY;

        return new WindowsJobLimitSummary(
            LimitFlags: limitFlags,
            ActiveProcessLimit: maxProcesses,
            JobMemoryLimitBytes: maxMemoryBytes,
            UiRestrictionFlags: Native.JOB_OBJECT_UILIMIT_ALL);
    }

    public static WindowsJobObjectHost Create(ConfinementSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var job = Native.CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObjectW failed.");
        }

        var iocp = IntPtr.Zero;
        var computed = ComputeLimits(spec);
        var limitSize = Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var buffer = Marshal.AllocHGlobal(limitSize);
        try
        {
            var limits = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            limits.BasicLimitInformation.LimitFlags = computed.LimitFlags;
            limits.BasicLimitInformation.ActiveProcessLimit = computed.ActiveProcessLimit;
            limits.JobMemoryLimit = (UIntPtr)computed.JobMemoryLimitBytes;

            Marshal.StructureToPtr(limits, buffer, fDeleteOld: false);
            Native.CheckWin32(
                Native.SetInformationJobObject(job, Native.JobObjectExtendedLimitInformation, buffer, limitSize),
                "SetInformationJobObject(ExtendedLimits)");

            // 0xFF = all JOB_OBJECT_UILIMIT_* flags (clipboard read/write, handles, desktop, display, system params, atoms, exit windows).
            Marshal.WriteInt32(buffer, unchecked((int)computed.UiRestrictionFlags));
            Native.CheckWin32(
                Native.SetInformationJobObject(job, Native.JobObjectBasicUIRestrictions, buffer, sizeof(int)),
                "SetInformationJobObject(BasicUIRestrictions)");

            iocp = Native.CreateIoCompletionPort(new IntPtr(-1), IntPtr.Zero, UIntPtr.Zero, 1);
            if (iocp != IntPtr.Zero)
            {
                var assoc = new Native.JOBOBJECT_ASSOCIATE_COMPLETION_PORT
                {
                    CompletionKey = job,
                    CompletionPort = iocp,
                };
                var assocSize = Marshal.SizeOf<Native.JOBOBJECT_ASSOCIATE_COMPLETION_PORT>();
                Marshal.StructureToPtr(assoc, buffer, fDeleteOld: false);
                _ = Native.SetInformationJobObject(job, Native.JobObjectAssociateCompletionPortInformation, buffer, assocSize);
            }

            return new WindowsJobObjectHost(job, iocp);
        }
        catch
        {
            if (iocp != IntPtr.Zero) { _ = Native.CloseHandle(iocp); }
            _ = Native.CloseHandle(job);
            throw;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public WindowsJobLimitSummary QueryLimits()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || _job == IntPtr.Zero, this);
            return QueryLimits(_job);
        }
    }

    internal static WindowsJobLimitSummary QueryLimits(IntPtr job)
    {
        var limitSize = Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var buffer = Marshal.AllocHGlobal(limitSize);
        try
        {
            Native.CheckWin32(
                Native.QueryInformationJobObject(job, Native.JobObjectExtendedLimitInformation, buffer, limitSize, out _),
                "QueryInformationJobObject(ExtendedLimits)");
            var extended = Marshal.PtrToStructure<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(buffer);

            Native.CheckWin32(
                Native.QueryInformationJobObject(job, Native.JobObjectBasicUIRestrictions, buffer, sizeof(int), out _),
                "QueryInformationJobObject(BasicUIRestrictions)");
            var uiRestrictions = unchecked((uint)Marshal.ReadInt32(buffer));

            return new WindowsJobLimitSummary(
                LimitFlags: extended.BasicLimitInformation.LimitFlags,
                ActiveProcessLimit: extended.BasicLimitInformation.ActiveProcessLimit,
                JobMemoryLimitBytes: extended.JobMemoryLimit.ToUInt64(),
                UiRestrictionFlags: uiRestrictions);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void TerminateAndDrain()
    {
        lock (_lock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _job == IntPtr.Zero)
            {
                return;
            }

            TerminateAndDrainJob(_job, _iocp);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_lock)
        {
            var job = _job;
            var iocp = _iocp;
            _job = IntPtr.Zero;
            _iocp = IntPtr.Zero;

            TerminateAndDrainJob(job, iocp);
            if (job != IntPtr.Zero) { _ = Native.CloseHandle(job); }
            if (iocp != IntPtr.Zero) { _ = Native.CloseHandle(iocp); }
        }
    }

    private static void TerminateAndDrainJob(IntPtr job, IntPtr iocp)
    {
        if (job == IntPtr.Zero)
        {
            return;
        }

        _ = Native.TerminateJobObject(job, 1);

        if (iocp == IntPtr.Zero)
        {
            return;
        }

        var deadline = Environment.TickCount64 + 2_000;
        while (Environment.TickCount64 < deadline)
        {
            if (!Native.GetQueuedCompletionStatus(iocp, out var msgId, out var key, out _, 50))
            {
                break;
            }

            if (key == job && msgId == Native.JOB_OBJECT_MSG_ACTIVE_PROCESS_ZERO)
            {
                break;
            }
        }
    }
}
