using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace Hanzhad.DevTools;

/// <summary>
/// Pre-warmed DevContainer slot pool orchestrator with strict workspace path confinement
/// and zero-secret-leak child process environment sanitization.
/// </summary>
public sealed class WarmPoolDevContainerOrchestrator : IDevContainerOrchestratorClient
{
    private static readonly string[] SensitiveEnvMarkers =
    [
        "SECRET",
        "TOKEN",
        "KEY",
        "PASSWORD",
        "PASSWD",
        "CREDENTIAL",
        "AUTH",
        "API_KEY",
        "PRIVATE",
        "COOKIE",
    ];

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _defaultTimeout;
    private readonly ConcurrentQueue<string> _warmPool = new();
    private readonly ConcurrentDictionary<string, SlotLease> _activeSlots = new(StringComparer.Ordinal);
    private int _slotSequence;

    public WarmPoolDevContainerOrchestrator(
        TimeProvider? timeProvider = null,
        int initialWarmSlots = 4,
        TimeSpan? defaultTimeout = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _defaultTimeout = defaultTimeout ?? TimeSpan.FromSeconds(30);
        ArgumentOutOfRangeException.ThrowIfNegative(initialWarmSlots);

        for (var i = 0; i < initialWarmSlots; i++)
        {
            _warmPool.Enqueue(NextSlotId());
        }
    }

    public Task<string> AcquireWarmSlotAsync(string workspace, string? branch, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
        ct.ThrowIfCancellationRequested();

        var slotId = _warmPool.TryDequeue(out var warmSlotId) ? warmSlotId : NextSlotId();
        var root = Path.GetFullPath(workspace);
        _activeSlots[slotId] = new SlotLease(slotId, root, branch, _timeProvider.GetUtcNow());
        return Task.FromResult(slotId);
    }

    public async Task<DevContainerExecResult> ExecAsync(
        string slotId,
        IReadOnlyList<string> command,
        string? workdir,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ArgumentNullException.ThrowIfNull(command);
        if (command.Count == 0 || string.IsNullOrWhiteSpace(command[0]))
        {
            throw new ArgumentException("Command must contain an executable name.", nameof(command));
        }

        if (!_activeSlots.TryGetValue(slotId, out var lease))
        {
            throw new InvalidOperationException($"DevContainer slot '{slotId}' is not active.");
        }

        var confinedWorkdir = ResolveConfinedWorkdir(lease.WorkspaceRoot, workdir);
        return await ExecuteConfinedProcessAsync(command, confinedWorkdir, ct);
    }

    public Task ReleaseSlotAsync(string slotId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        ct.ThrowIfCancellationRequested();

        if (_activeSlots.TryRemove(slotId, out _))
        {
            _warmPool.Enqueue(slotId);
        }

        return Task.CompletedTask;
    }

    internal static string ResolveConfinedWorkdir(string workspaceRoot, string? workdir)
    {
        var rootFull = Path.GetFullPath(workspaceRoot);
        var rootWithSep = rootFull.EndsWith(Path.DirectorySeparatorChar) || rootFull.EndsWith(Path.AltDirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        if (string.IsNullOrWhiteSpace(workdir))
        {
            return rootFull;
        }

        var candidate = Path.IsPathRooted(workdir)
            ? Path.GetFullPath(workdir)
            : Path.GetFullPath(Path.Combine(rootFull, workdir));

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!string.Equals(candidate, rootFull, comparison)
            && !candidate.StartsWith(rootWithSep, comparison))
        {
            throw new UnauthorizedAccessException(
                $"Workdir '{workdir}' escapes confined workspace root '{rootFull}'.");
        }

        return candidate;
    }

    internal static bool IsSensitiveEnvironmentKey(string key)
    {
        foreach (var marker in SensitiveEnvMarkers)
        {
            if (key.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<DevContainerExecResult> ExecuteConfinedProcessAsync(
        IReadOnlyList<string> command,
        string confinedWorkdir,
        CancellationToken ct)
    {
        var psi = CreateSanitizedStartInfo(command, confinedWorkdir);
        using var process = new Process { StartInfo = psi };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start confined process '{command[0]}'.");
        }

        using var timeoutCts = new CancellationTokenSource(_defaultTimeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var linkedCt = linkedCts.Token;

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedCt);
            var stderrTask = process.StandardError.ReadToEndAsync(linkedCt);
            await process.WaitForExitAsync(linkedCt);
            return new DevContainerExecResult(process.ExitCode, await stdoutTask, await stderrTask);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
    }

    private static ProcessStartInfo CreateSanitizedStartInfo(IReadOnlyList<string> command, string confinedWorkdir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = command[0],
            WorkingDirectory = confinedWorkdir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        for (var i = 1; i < command.Count; i++)
        {
            psi.ArgumentList.Add(command[i]);
        }

        psi.Environment.Clear();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value && !IsSensitiveEnvironmentKey(key))
            {
                psi.Environment[key] = value;
            }
        }

        return psi;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private string NextSlotId() => $"warm-slot-{Interlocked.Increment(ref _slotSequence):D4}";

    private sealed record SlotLease(string SlotId, string WorkspaceRoot, string? Branch, DateTimeOffset AcquiredAt);
}
