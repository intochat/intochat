using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Tests.Unit.Sandbox;

[SupportedOSPlatform("windows")]
public sealed class WindowsAppContainerDecompositionFacts
{
    [Fact]
    public void WindowsJobObjectHostEnforcesLimitsAndIsIdempotentOnTerminateAndDispose()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Win32 Job Object host requires Windows."); return; }

        var spec = new ConfinementSpec(
            SandboxId: "sbx-job-host",
            ExecutablePath: "cmd.exe",
            Arguments: [],
            WorkingDirectory: Path.GetTempPath(),
            ReadOnlyPaths: [],
            ReadWritePaths: [],
            CleanEnvironment: new Dictionary<string, string>(),
            MaxMemoryBytes: 512L * 1024 * 1024,
            MaxProcesses: 8);

        var host = WindowsJobObjectHost.Create(spec);
        try
        {
            Assert.NotEqual(IntPtr.Zero, host.JobHandle);

            var live = host.QueryLimits();
            Assert.Equal(8u, live.ActiveProcessLimit);
            Assert.Equal(512UL * 1024UL * 1024UL, live.JobMemoryLimitBytes);
            Assert.Equal(0xFFu, live.UiRestrictionFlags);
            Assert.True((live.LimitFlags & 0x00002000u) != 0, "JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE must be set.");
            Assert.True((live.LimitFlags & 0x00000400u) != 0, "JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION must be set.");

            // TerminateAndDrain must be safe to call multiple times on an empty or active job.
            host.TerminateAndDrain();
            host.TerminateAndDrain();
        }
        finally
        {
            host.Dispose();
        }

        // Second Dispose must be a no-op; subsequent queries must fail closed with ObjectDisposedException.
        host.Dispose();
        Assert.Throws<ObjectDisposedException>(() => host.QueryLimits());
        Assert.Throws<ObjectDisposedException>(() => _ = host.JobHandle);
    }

    [Fact]
    public void WindowsAppContainerAclManagerCachesReadOnlyGrantsAndDeterministicallyRevokesTemporaryModifyGrants()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Win32 NTFS ACL manager requires Windows."); return; }

        var tempDir = Directory.CreateTempSubdirectory("intochat-acl-mgr-");
        var roDir = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "ro"));
        var rwDir = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "rw"));

        try
        {
            var manager = new WindowsAppContainerAclManager(logger: null);
            // Well-known ALL APPLICATION PACKAGES SID (S-1-15-2-1) is valid on every Windows host.
            var sid = new SecurityIdentifier("S-1-15-2-1");

            // Cacheable ReadAndExecute grant should populate the instance cache once.
            manager.GrantDirectoryAccess(roDir.FullName, sid, FileSystemRights.ReadAndExecute, cacheable: true);
            Assert.Equal(1, manager.CachedGrantCount);
            manager.GrantDirectoryAccess(roDir.FullName, sid, FileSystemRights.ReadAndExecute, cacheable: true);
            Assert.Equal(1, manager.CachedGrantCount);

            // Non-cacheable Modify grant must NOT enter the cache and must be revocable.
            manager.GrantDirectoryAccess(rwDir.FullName, sid, FileSystemRights.Modify, cacheable: false);
            Assert.Equal(1, manager.CachedGrantCount);

            Assert.True(HasExplicitAccessRuleForSid(rwDir.FullName, sid));

            manager.RevokeGrantedAccess([(rwDir.FullName, sid)]);
            Assert.False(HasExplicitAccessRuleForSid(rwDir.FullName, sid));

            // Standard Windows folders are recognized as already package-readable.
            var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            Assert.True(WindowsAppContainerAclManager.IsStandardWindowsPackageReadableFolder(systemDir));
            Assert.False(WindowsAppContainerAclManager.IsStandardWindowsPackageReadableFolder(tempDir.FullName));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RunAsyncBuiltOnStartSessionClosesStdinCapturesStdoutStderrAndPreservesExitCode()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("WindowsAppContainerRunner requires Windows."); return; }

        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-run-unified-");
        try
        {
            var cmdExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            var runner = new WindowsAppContainerRunner();

            // 1. Concurrent stdout + stderr capture + non-zero exit code preservation.
            var spec = new ConfinementSpec(
                SandboxId: "sbx-stdout-stderr",
                ExecutablePath: cmdExe,
                Arguments: ["/d", "/c", "echo OUT_LINE & echo ERR_LINE 1>&2 & exit /b 42"],
                WorkingDirectory: tempDir.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [tempDir.FullName],
                CleanEnvironment: new Dictionary<string, string>(),
                Timeout: TimeSpan.FromSeconds(10));

            var result = await runner.RunAsync(spec, ct);

            Assert.False(result.TimedOut);
            Assert.Equal(42, result.ExitCode);
            Assert.Contains("OUT_LINE", result.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("ERR_LINE", result.StandardError, StringComparison.Ordinal);

            // 2. Immediate stdin EOF: `more` reads stdin until EOF; without immediate close it would hang until timeout.
            var eofSpec = new ConfinementSpec(
                SandboxId: "sbx-stdin-eof",
                ExecutablePath: cmdExe,
                Arguments: ["/d", "/c", "more"],
                WorkingDirectory: tempDir.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [tempDir.FullName],
                CleanEnvironment: new Dictionary<string, string>(),
                Timeout: TimeSpan.FromSeconds(10));

            var eofResult = await runner.RunAsync(eofSpec, ct);

            Assert.False(eofResult.TimedOut);
            Assert.Equal(0, eofResult.ExitCode);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RunAsyncCancellationTerminatesJobTreeAndPropagatesOperationCanceledException()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("WindowsAppContainerRunner requires Windows."); return; }

        var tempDir = Directory.CreateTempSubdirectory("intochat-run-cancel-");
        try
        {
            var powershellExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            var pidFile = Path.Combine(tempDir.FullName, "cancel-child.pid");
            var script = $"[System.IO.File]::WriteAllText('{pidFile.Replace("'", "''", StringComparison.Ordinal)}', $PID.ToString()); while ($true) {{ Start-Sleep -Milliseconds 50 }}";

            var runner = new WindowsAppContainerRunner();
            var spec = new ConfinementSpec(
                SandboxId: "sbx-cancel-kill",
                ExecutablePath: powershellExe,
                Arguments: ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
                WorkingDirectory: tempDir.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [tempDir.FullName],
                CleanEnvironment: new Dictionary<string, string>(),
                Timeout: TimeSpan.FromSeconds(30));

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(spec, cts.Token));

            if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out var childPid))
            {
                try
                {
                    using var proc = Process.GetProcessById(childPid);
                    Assert.True(proc.HasExited || proc.WaitForExit(2_000), $"Process {childPid} survived cancellation.");
                }
                catch (ArgumentException)
                {
                    // Process already exited and removed from OS table.
                }
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static bool HasExplicitAccessRuleForSid(string folder, SecurityIdentifier sid)
    {
        var security = new DirectoryInfo(folder).GetAccessControl();
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier));
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.IdentityReference.Equals(sid))
            {
                return true;
            }
        }

        return false;
    }
}
