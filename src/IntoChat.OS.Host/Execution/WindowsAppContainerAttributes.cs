using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Native = IntoChat.OS.Host.Execution.WindowsConfinementNative;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal sealed class WindowsAppContainerAllocations : IDisposable
{
    public readonly List<IntPtr> Pinned = [];
    public IntPtr AttrList;
    public IntPtr EnvBlockPtr;
    public IntPtr AppContainerSid;
    public IntPtr CapabilitySid;

    public void Dispose()
    {
        if (EnvBlockPtr != IntPtr.Zero) { Marshal.FreeHGlobal(EnvBlockPtr); }
        if (AttrList != IntPtr.Zero)
        {
            Native.DeleteProcThreadAttributeList(AttrList);
            Marshal.FreeHGlobal(AttrList);
        }

        foreach (var ptr in Pinned) { Marshal.FreeHGlobal(ptr); }
        if (CapabilitySid != IntPtr.Zero) { _ = Native.LocalFree(CapabilitySid); }
        if (AppContainerSid != IntPtr.Zero) { _ = Native.FreeSid(AppContainerSid); }
    }
}

[SupportedOSPlatform("windows")]
internal static class WindowsAppContainerAttributes
{
    public static IntPtr InitializeAttributeList(int attributeCount)
    {
        var attrSize = IntPtr.Zero;
        _ = Native.InitializeProcThreadAttributeList(IntPtr.Zero, attributeCount, 0, ref attrSize);
        var attrList = Marshal.AllocHGlobal(attrSize);
        Native.CheckWin32(
            Native.InitializeProcThreadAttributeList(attrList, attributeCount, 0, ref attrSize),
            "InitializeProcThreadAttributeList");
        return attrList;
    }

    public static void AttachHandleList(
        IntPtr attrList,
        List<IntPtr> pinned,
        IntPtr childStdIn,
        IntPtr childStdOut,
        IntPtr childStdErr)
    {
        var handleArray = Marshal.AllocHGlobal(IntPtr.Size * 3);
        pinned.Add(handleArray);
        Marshal.WriteIntPtr(handleArray, 0, childStdIn);
        Marshal.WriteIntPtr(handleArray, IntPtr.Size, childStdOut);
        Marshal.WriteIntPtr(handleArray, IntPtr.Size * 2, childStdErr);
        Native.CheckWin32(
            Native.UpdateProcThreadAttribute(
                attrList,
                0,
                Native.PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                handleArray,
                IntPtr.Size * 3,
                IntPtr.Zero,
                IntPtr.Zero),
            "UpdateProcThreadAttribute(HANDLE_LIST)");
    }

    public static void AttachJobObject(IntPtr attrList, List<IntPtr> pinned, IntPtr job)
    {
        var jobPtr = Marshal.AllocHGlobal(IntPtr.Size);
        pinned.Add(jobPtr);
        Marshal.WriteIntPtr(jobPtr, job);
        Native.CheckWin32(
            Native.UpdateProcThreadAttribute(
                attrList,
                0,
                Native.PROC_THREAD_ATTRIBUTE_JOB_LIST,
                jobPtr,
                IntPtr.Size,
                IntPtr.Zero,
                IntPtr.Zero),
            "UpdateProcThreadAttribute(JOB_LIST)");
    }

    public static (IntPtr CapPtr, uint CapCount) AllocateCapabilities(ConfinementSpec spec, WindowsAppContainerAllocations allocs)
    {
        if (spec.Network != NetworkPolicy.PublicInternetOnly)
        {
            return (IntPtr.Zero, 0);
        }

        Native.CheckWin32(Native.ConvertStringSidToSidW("S-1-15-3-1", out allocs.CapabilitySid), "ConvertStringSidToSidW(internetClient)");
        var capPtr = Marshal.AllocHGlobal(IntPtr.Size * 2);
        allocs.Pinned.Add(capPtr);
        Marshal.WriteIntPtr(capPtr, 0, allocs.CapabilitySid);
        Marshal.WriteInt32(capPtr, IntPtr.Size, 0x4);
        return (capPtr, 1);
    }

    public static void AttachSecurityCapabilities(
        IntPtr attrList,
        List<IntPtr> pinned,
        IntPtr appContainerSid,
        IntPtr capPtr,
        uint capCount)
    {
        var secCaps = new Native.SECURITY_CAPABILITIES
        {
            AppContainerSid = appContainerSid,
            Capabilities = capPtr,
            CapabilityCount = capCount,
        };
        var secCapsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<Native.SECURITY_CAPABILITIES>());
        pinned.Add(secCapsPtr);
        Marshal.StructureToPtr(secCaps, secCapsPtr, fDeleteOld: false);

        Native.CheckWin32(
            Native.UpdateProcThreadAttribute(
                attrList,
                0,
                Native.PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES,
                secCapsPtr,
                Marshal.SizeOf<Native.SECURITY_CAPABILITIES>(),
                IntPtr.Zero,
                IntPtr.Zero),
            "UpdateProcThreadAttribute(SECURITY_CAPABILITIES)");
    }

    public static Native.PROCESS_INFORMATION CreateConfinedProcess(
        string workDir,
        string commandLineText,
        IntPtr attrList,
        IntPtr envBlockPtr,
        IntPtr childStdIn,
        IntPtr childStdOut,
        IntPtr childStdErr)
    {
        var startup = new Native.STARTUPINFOEX();
        startup.StartupInfo.cb = Marshal.SizeOf<Native.STARTUPINFOEX>();
        startup.StartupInfo.dwFlags = Native.STARTF_USESTDHANDLES;
        startup.StartupInfo.hStdInput = childStdIn;
        startup.StartupInfo.hStdOutput = childStdOut;
        startup.StartupInfo.hStdError = childStdErr;
        startup.lpAttributeList = attrList;

        var mutableCmd = (commandLineText + '\0').ToCharArray();
        var creationFlags = Native.EXTENDED_STARTUPINFO_PRESENT | Native.CREATE_UNICODE_ENVIRONMENT | Native.CREATE_NO_WINDOW;
        Native.CheckWin32(
            Native.CreateProcessW(null, mutableCmd, IntPtr.Zero, IntPtr.Zero, true, creationFlags, envBlockPtr, workDir, ref startup, out var info),
            "CreateProcessW");
        return info;
    }
}
