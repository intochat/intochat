// os-only: Live Windows confined process session with deterministic Paper 19 teardown ordering.
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Native = IntoChat.OS.Host.Execution.WindowsAppContainerRunner.Native;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal sealed class WindowsConfinedProcessSession : ConfinedProcessSession
{
    private readonly SafeProcessHandle _processHandle;
    private readonly WindowsJobObjectHost _jobHost;
    private readonly WindowsAppContainerAclManager _aclManager;
    private readonly ILogger? _logger;
    private readonly IReadOnlyList<(string Folder, SecurityIdentifier Sid)> _grantedWorkDirs;
    private int _disposed;

    public WindowsConfinedProcessSession(
        int processId,
        SafeProcessHandle processHandle,
        WindowsJobObjectHost jobHost,
        WindowsAppContainerAclManager aclManager,
        ILogger? logger,
        ConfinementMode effectiveMode,
        string tempDirectory,
        StreamWriter standardInput,
        StreamReader standardOutput,
        StreamReader standardError,
        IReadOnlyList<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs)
    {
        ProcessId = processId;
        _processHandle = processHandle;
        _jobHost = jobHost;
        _aclManager = aclManager;
        _logger = logger;
        EffectiveMode = effectiveMode;
        TempDirectory = tempDirectory;
        StandardInput = standardInput;
        StandardOutput = standardOutput;
        StandardError = standardError;
        _grantedWorkDirs = grantedWorkDirs;
    }

    public override int ProcessId { get; }

    public override ConfinementMode EffectiveMode { get; }

    public override string TempDirectory { get; }

    public override StreamWriter StandardInput { get; }

    public override StreamReader StandardOutput { get; }

    public override StreamReader StandardError { get; }

    public override bool HasExited
    {
        get
        {
            if (Volatile.Read(ref _disposed) != 0 || _processHandle.IsClosed || _processHandle.IsInvalid)
            {
                return true;
            }

            try
            {
                return Native.WaitForSingleObject(_processHandle, 0) == Native.WAIT_OBJECT_0;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }
    }

    public override int ExitCode
    {
        get
        {
            if (_processHandle.IsClosed || _processHandle.IsInvalid)
            {
                return -1;
            }

            try
            {
                return Native.GetExitCodeProcess(_processHandle, out var raw)
                    ? unchecked((int)raw)
                    : -1;
            }
            catch (ObjectDisposedException)
            {
                return -1;
            }
        }
    }

    internal WindowsJobLimitSummary QueryJobLimits() => _jobHost.QueryLimits();

    public override Task WaitForExitAsync(CancellationToken cancellationToken = default)
    {
        if (HasExited)
        {
            return Task.CompletedTask;
        }

        return WaitForProcessHandleAsync(_processHandle, cancellationToken);
    }

    public override void Kill()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _jobHost.TerminateAndDrain();
    }

    public override ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        TryDisposeStream(StandardInput, "StandardInput");
        TryDisposeStream(StandardOutput, "StandardOutput");
        TryDisposeStream(StandardError, "StandardError");

        // Paper 19 invariant: always terminate & drain the entire Job Object BEFORE revoking ACLs or purging tempDir.
        _jobHost.Dispose();
        _processHandle.Dispose();

        _aclManager.RevokeGrantedAccess(_grantedWorkDirs);
        WindowsAppContainerRunner.TryPurgeDirectory(TempDirectory, _logger);
        return ValueTask.CompletedTask;
    }

    private void TryDisposeStream(IDisposable stream, string streamName)
    {
        try
        {
            stream.Dispose();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or IOException)
        {
            if (_logger is not null)
            {
                _logger.LogDebug(ex, "Ignoring {StreamName} dispose failure during confined session teardown.", streamName);
            }
            else
            {
                Trace.TraceWarning("Ignoring {0} dispose failure during confined session teardown: {1}", streamName, ex.Message);
            }
        }
    }

    private static Task WaitForProcessHandleAsync(SafeProcessHandle handle, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitObject = new WindowsAppContainerRunner.ProcessWaitHandle(handle);

        RegisteredWaitHandle? registeredWait = null;
        CancellationTokenRegistration ctr = default;

        registeredWait = ThreadPool.RegisterWaitForSingleObject(
            waitObject,
            (state, _) =>
            {
                var source = (TaskCompletionSource<bool>)state!;
                source.TrySetResult(true);
            },
            tcs,
            Timeout.Infinite,
            executeOnlyOnce: true);

        if (cancellationToken.CanBeCanceled)
        {
            ctr = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(),
                tcs);
        }

        return CleanupAfterAsync(tcs.Task, registeredWait, waitObject, ctr);
    }

    private static async Task CleanupAfterAsync(
        Task task,
        RegisteredWaitHandle registeredWait,
        WaitHandle waitHandle,
        CancellationTokenRegistration ctr)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        finally
        {
            _ = registeredWait.Unregister(null);
            await ctr.DisposeAsync().ConfigureAwait(false);
            waitHandle.Dispose();
        }
    }
}
