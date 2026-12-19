using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Logging;
using Native = IntoChat.OS.Host.Execution.WindowsConfinementNative;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal sealed class WindowsAppContainerLauncher
{
    private readonly ILogger _logger;
    private readonly WindowsAppContainerRunner.CreateAppContainerProfileDelegate _createAppContainerProfile;
    private readonly WindowsAppContainerAclManager _aclManager;

    public WindowsAppContainerLauncher(
        ILogger logger,
        WindowsAppContainerRunner.CreateAppContainerProfileDelegate createAppContainerProfile,
        WindowsAppContainerAclManager aclManager)
    {
        _logger = logger;
        _createAppContainerProfile = createAppContainerProfile;
        _aclManager = aclManager;
    }

    public Native.PROCESS_INFORMATION LaunchWithFallback(
        ConfinementSpec spec, string workDir, string tempDir, string commandLineText, string unicodeEnvBlock,
        IntPtr job, WindowsAppContainerProcessPipes pipes, List<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs, out ConfinementMode effectiveMode)
    {
        if (spec.PreferAppContainer || spec.UseLessPrivilegedAppContainer)
        {
            try
            {
                return LaunchNativeProcess(spec, workDir, tempDir, commandLineText, unicodeEnvBlock, job, pipes, useAppContainer: true, grantedWorkDirs, out effectiveMode);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
            {
                _aclManager.RevokeGrantedAccess(grantedWorkDirs);
                grantedWorkDirs.Clear();
                LogDegradedFallback(spec, ex);
            }
        }
        return LaunchNativeProcess(spec, workDir, tempDir, commandLineText, unicodeEnvBlock, job, pipes, useAppContainer: false, grantedWorkDirs, out effectiveMode);
    }

    private Native.PROCESS_INFORMATION LaunchNativeProcess(
        ConfinementSpec spec, string workDir, string tempDir, string commandLineText, string unicodeEnvBlock,
        IntPtr job, WindowsAppContainerProcessPipes pipes, bool useAppContainer, List<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs, out ConfinementMode effectiveMode)
    {
        using var allocs = new WindowsAppContainerAllocations();
        var isLpac = useAppContainer && spec.UseLessPrivilegedAppContainer;
        allocs.AttrList = WindowsAppContainerAttributes.InitializeAttributeList(2 + (useAppContainer ? 1 : 0) + (isLpac ? 1 : 0));
        WindowsAppContainerAttributes.AttachHandleList(allocs.AttrList, allocs.Pinned, pipes.InRead, pipes.OutWrite, pipes.ErrWrite);
        WindowsAppContainerAttributes.AttachJobObject(allocs.AttrList, allocs.Pinned, job);
        if (useAppContainer) { ConfigureAppContainerAttributes(spec, workDir, tempDir, isLpac, allocs, grantedWorkDirs); }
        allocs.EnvBlockPtr = Marshal.StringToHGlobalUni(unicodeEnvBlock);
        var processInfo = WindowsAppContainerAttributes.CreateConfinedProcess(workDir, commandLineText, allocs.AttrList, allocs.EnvBlockPtr, pipes.InRead, pipes.OutWrite, pipes.ErrWrite);
        effectiveMode = useAppContainer ? (spec.UseLessPrivilegedAppContainer ? ConfinementMode.LessPrivilegedAppContainer : ConfinementMode.AppContainer) : ConfinementMode.JobObject;
        return processInfo;
    }

    private void ConfigureAppContainerAttributes(
        ConfinementSpec spec, string workDir, string tempDir, bool isLpac, WindowsAppContainerAllocations allocs, List<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs)
    {
        allocs.AppContainerSid = CreateOrDeriveAppContainerSid(spec.SandboxId, workDir);
        _aclManager.GrantProcessAccess(spec, workDir, tempDir, new SecurityIdentifier(allocs.AppContainerSid), grantedWorkDirs);
        var (capPtr, capCount) = WindowsAppContainerAttributes.AllocateCapabilities(spec, allocs);
        WindowsAppContainerAttributes.AttachSecurityCapabilities(allocs.AttrList, allocs.Pinned, allocs.AppContainerSid, capPtr, capCount);
        if (!isLpac) { return; }
        var lpacPolicy = Marshal.AllocHGlobal(sizeof(int));
        allocs.Pinned.Add(lpacPolicy);
        Marshal.WriteInt32(lpacPolicy, Native.PROCESS_CREATION_ALL_APPLICATION_PACKAGES_OPT_OUT);
        Native.CheckWin32(Native.UpdateProcThreadAttribute(allocs.AttrList, 0, Native.PROC_THREAD_ATTRIBUTE_ALL_APPLICATION_PACKAGES_POLICY, lpacPolicy, sizeof(int), IntPtr.Zero, IntPtr.Zero), "UpdateProcThreadAttribute(ALL_APPLICATION_PACKAGES_POLICY)");
    }

    private IntPtr CreateOrDeriveAppContainerSid(string sandboxId, string workDir)
    {
        var hashHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sandboxId + "|" + workDir.ToLowerInvariant())))[..16];
        var profileName = "intochat.sbx." + hashHex.ToLowerInvariant();
        var hr = _createAppContainerProfile(profileName, "IntoChat OS Sandbox", "Confined IntoChat OS child process", IntPtr.Zero, 0, out var sid);
        if (hr == unchecked((int)0x800700B7))
        {
            hr = Native.DeriveAppContainerSidFromAppContainerName(profileName, out sid);
        }

        if (hr != 0 || sid == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateAppContainerProfile failed with HRESULT 0x{hr:X8}.");
        }

        return sid;
    }

    private void LogDegradedFallback(ConfinementSpec spec, Exception ex)
    {
        var limits = WindowsJobObjectHost.ComputeLimits(spec);
        _logger.LogWarning(
            ex,
            "AppContainer isolation unavailable for sandbox {SandboxId} (LPAC={UseLpac}); falling back to degraded JobObject confinement while unconditionally enforcing Win32 Job Object limits (MemoryBytes={MaxMemoryBytes}, ActiveProcesses={MaxProcesses}, UIRestrictions=0x{UiRestrictions:X}, KillOnClose=true), 3-handle stdio allowlist, sanitized environment, and temp-dir purge.",
            spec.SandboxId,
            spec.UseLessPrivilegedAppContainer,
            limits.JobMemoryLimitBytes,
            limits.ActiveProcessLimit,
            limits.UiRestrictionFlags);
    }
}
