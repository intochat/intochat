using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using Native = IntoChat.OS.Host.Execution.WindowsConfinementNative;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
public sealed class WindowsAppContainerRunner : ConfinedProcessRunnerBase
{
    internal delegate int CreateAppContainerProfileDelegate(
        string pszAppContainerName,
        string pszDisplayName,
        string pszDescription,
        IntPtr pCapabilities,
        uint dwCapabilityCount,
        out IntPtr ppSidAppContainerSid);

    private readonly WindowsAppContainerAclManager _aclManager;
    private readonly WindowsAppContainerLauncher _launcher;

    public WindowsAppContainerRunner(ILogger<WindowsAppContainerRunner>? logger = null)
        : this(logger, Native.CreateAppContainerProfile)
    {
    }

    internal WindowsAppContainerRunner(
        ILogger<WindowsAppContainerRunner>? logger,
        CreateAppContainerProfileDelegate createAppContainerProfile)
        : base((ILogger?)logger ?? NullLogger<WindowsAppContainerRunner>.Instance)
    {
        _aclManager = new WindowsAppContainerAclManager(Logger);
        _launcher = new WindowsAppContainerLauncher(
            Logger,
            createAppContainerProfile ?? Native.CreateAppContainerProfile,
            _aclManager);
    }

    internal static WindowsJobLimitSummary ComputeJobLimits(ConfinementSpec spec)
        => WindowsJobObjectHost.ComputeLimits(spec);

    public static IReadOnlyDictionary<string, string> BuildCleanEnvironmentDictionary(
        ConfinementSpec spec,
        string tempDirectory)
        => ConfinedEnvironmentBuilder.BuildCleanWindowsDictionary(spec, tempDirectory);

    public static string BuildUnicodeEnvironmentBlock(IReadOnlyDictionary<string, string> variables)
        => ConfinedEnvironmentBuilder.BuildUnicodeEnvironmentBlock(variables);

    public static string FormatCommandLine(string executablePath, IReadOnlyList<string> arguments)
        => ConfinedEnvironmentBuilder.FormatCommandLine(executablePath, arguments);

    public override ConfinedProcessSession StartSession(ConfinementSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkingDirectory);
        return !OperatingSystem.IsWindows() ? new PosixConfinedProcessRunner().StartSession(spec) : StartWindowsSession(spec);
    }

    private ConfinedProcessSession StartWindowsSession(ConfinementSpec spec)
    {
        var (workDir, tempDir) = (Path.GetFullPath(spec.WorkingDirectory), CreateSessionTempDirectory(spec.SandboxId, createAppDataSubdirs: true));
        System.IO.Directory.CreateDirectory(workDir);
        var unicodeEnvBlock = BuildUnicodeEnvironmentBlock(BuildCleanEnvironmentDictionary(spec, tempDir));
        var commandLineText = FormatCommandLine(spec.ExecutablePath, spec.Arguments);
        var jobHost = WindowsJobObjectHost.Create(spec);
        var grantedWorkDirs = new List<(string Folder, SecurityIdentifier Sid)>();
        var pipes = WindowsAppContainerProcessPipes.Create();
        try
        {
            var procInfo = _launcher.LaunchWithFallback(spec, workDir, tempDir, commandLineText, unicodeEnvBlock, jobHost.JobHandle, pipes, grantedWorkDirs, out var effectiveMode);
            var (stdinWriter, stdoutReader, stderrReader) = pipes.DetachParentStreamsAndCloseChildEnds(procInfo.hThread);
            return new WindowsConfinedProcessSession(procInfo.dwProcessId, new SafeProcessHandle(procInfo.hProcess, ownsHandle: true), jobHost, _aclManager, Logger, effectiveMode, tempDir, stdinWriter, stdoutReader, stderrReader, grantedWorkDirs);
        }
        catch { pipes.Dispose(); jobHost.Dispose(); _aclManager.RevokeGrantedAccess(grantedWorkDirs); TryPurgeDirectory(tempDir, Logger); throw; }
    }

    protected override Task<ConfinedProcessResult>? TryDelegatePlatformRun(
        ConfinementSpec spec,
        CancellationToken cancellationToken)
        => OperatingSystem.IsWindows() ? null : new PosixConfinedProcessRunner().RunAsync(spec, cancellationToken);

    internal static string CreateSessionTempDirectory(string sandboxId)
        => ConfinedProcessRunnerBase.CreateSessionTempDirectory(sandboxId, createAppDataSubdirs: true);

    internal static new void TryPurgeDirectory(string directory, ILogger? logger)
        => ConfinedProcessRunnerBase.TryPurgeDirectory(directory, logger);
}
