using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Execution;

internal sealed class PosixConfinedProcessSession : ConfinedProcessSession
{
    private readonly Process _process;
    private readonly LinuxCgroupV2Lease? _cgroupLease;
    private readonly ILogger _logger;
    private int _disposed;

    public PosixConfinedProcessSession(
        Process process,
        ConfinementMode effectiveMode,
        string tempDirectory,
        LinuxCgroupV2Lease? cgroupLease,
        ILogger logger)
    {
        _process = process;
        EffectiveMode = effectiveMode;
        TempDirectory = tempDirectory;
        _cgroupLease = cgroupLease;
        _logger = logger;
    }

    public override int ProcessId => _process.Id;

    public override ConfinementMode EffectiveMode { get; }

    public override string TempDirectory { get; }

    public override StreamWriter StandardInput => _process.StandardInput;

    public override StreamReader StandardOutput => _process.StandardOutput;

    public override StreamReader StandardError => _process.StandardError;

    public override bool HasExited => TryReadHasExited();

    public override int ExitCode => TryReadExitCode();

    public override Task WaitForExitAsync(CancellationToken cancellationToken = default)
        => _process.WaitForExitAsync(cancellationToken);

    public override void Kill() => KillEntireProcessTree(_process, _logger);

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        KillEntireProcessTree(_process, _logger);
        _cgroupLease?.Dispose();
        _process.Dispose();
        await ConfinedProcessRunnerBase.TryPurgeDirectoryAsync(TempDirectory, _logger).ConfigureAwait(false);
    }

    private bool TryReadHasExited()
    {
        try
        {
            return _process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private int TryReadExitCode()
    {
        try
        {
            return _process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            return -1;
        }
    }

    private static void KillEntireProcessTree(Process process, ILogger logger)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(3_000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            logger.LogWarning(ex, "PosixConfinedProcessRunner failed to terminate process tree.");
        }
    }
}
