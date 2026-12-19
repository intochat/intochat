using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using Native = IntoChat.OS.Host.Execution.WindowsConfinementNative;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal sealed class ProcessWaitHandle : WaitHandle
{
    private readonly SafeProcessHandle _processHandle;
    private bool _addedRef;

    public ProcessWaitHandle(SafeProcessHandle processHandle)
    {
        _processHandle = processHandle;
        _processHandle.DangerousAddRef(ref _addedRef);
        SafeWaitHandle = new SafeWaitHandle(processHandle.DangerousGetHandle(), ownsHandle: false);
    }

    protected override void Dispose(bool explicitDisposing)
    {
        base.Dispose(explicitDisposing);
        if (_addedRef)
        {
            _addedRef = false;
            _processHandle.DangerousRelease();
        }
    }
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsConfinedProcessSession : ConfinedProcessSession
{
    private readonly SafeProcessHandle _processHandle;
    private readonly WindowsJobObjectHost _jobHost;
    private readonly WindowsAppContainerAclManager _aclManager;
    private readonly ILogger _logger;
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
        _logger = logger ?? NullLogger<WindowsConfinedProcessSession>.Instance;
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

    public override bool HasExited => IsHandleSignaled();

    public override int ExitCode => ReadExitCode();

    internal WindowsJobLimitSummary QueryJobLimits() => _jobHost.QueryLimits();

    public override Task WaitForExitAsync(CancellationToken cancellationToken = default)
        => HasExited ? Task.CompletedTask : WaitForProcessHandleAsync(_processHandle, cancellationToken);

    public override void Kill()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _jobHost.TerminateAndDrain();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        TryDisposeStream(StandardInput, "StandardInput");
        TryDisposeStream(StandardOutput, "StandardOutput");
        TryDisposeStream(StandardError, "StandardError");

        _jobHost.Dispose();
        _processHandle.Dispose();

        _aclManager.RevokeGrantedAccess(_grantedWorkDirs);
        await ConfinedProcessRunnerBase.TryPurgeDirectoryAsync(TempDirectory, _logger).ConfigureAwait(false);
    }

    private bool IsHandleSignaled()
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

    private int ReadExitCode()
    {
        if (_processHandle.IsClosed || _processHandle.IsInvalid)
        {
            return -1;
        }

        try
        {
            return Native.GetExitCodeProcess(_processHandle, out var raw) ? unchecked((int)raw) : -1;
        }
        catch (ObjectDisposedException)
        {
            return -1;
        }
    }

    private void TryDisposeStream(IDisposable stream, string streamName)
    {
        try
        {
            stream.Dispose();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or IOException)
        {
            _logger.LogDebug(ex, "Ignoring {StreamName} dispose failure during confined session teardown.", streamName);
        }
    }

    private static Task WaitForProcessHandleAsync(SafeProcessHandle handle, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitObject = new ProcessWaitHandle(handle);

        var registeredWait = ThreadPool.RegisterWaitForSingleObject(
            waitObject,
            static (state, _) => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
            tcs,
            Timeout.Infinite,
            executeOnlyOnce: true);

        var ctr = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(), tcs)
            : default;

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
