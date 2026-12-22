using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Execution;

public abstract class ConfinedProcessRunnerBase : IConfinedProcessRunner
{
    protected ILogger Logger { get; }

    protected ConfinedProcessRunnerBase(ILogger logger)
    {
        Logger = logger;
    }

    public abstract ConfinedProcessSession StartSession(ConfinementSpec spec);

    public async Task<ConfinedProcessResult> RunAsync(
        ConfinementSpec spec,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkingDirectory);

        if (TryDelegatePlatformRun(spec, cancellationToken) is { } delegated)
        {
            return await delegated.ConfigureAwait(false);
        }

        return await ExecuteSessionToCompletionAsync(spec, cancellationToken).ConfigureAwait(false);
    }

    protected virtual Task<ConfinedProcessResult>? TryDelegatePlatformRun(
        ConfinementSpec spec,
        CancellationToken cancellationToken)
        => null;

    private async Task<ConfinedProcessResult> ExecuteSessionToCompletionAsync(
        ConfinementSpec spec,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        await using var session = StartSession(spec);
        session.StandardInput.Close();

        var stdoutTask = session.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = session.StandardError.ReadToEndAsync(CancellationToken.None);
        var timedOut = await WaitSessionAsync(session, spec.EffectiveTimeout, cancellationToken).ConfigureAwait(false);

        session.Kill();
        var exitCode = timedOut ? -1 : session.ExitCode;
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        sw.Stop();

        return new ConfinedProcessResult(
            ExitCode: exitCode,
            StandardOutput: stdout,
            StandardError: stderr,
            TimedOut: timedOut,
            Duration: sw.Elapsed,
            EffectiveMode: session.EffectiveMode);
    }

    private static async Task<bool> WaitSessionAsync(
        ConfinedProcessSession session,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await session.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return true;
        }
        catch (OperationCanceledException)
        {
            session.Kill();
            throw;
        }
    }

    internal static string CreateSessionTempDirectory(string sandboxId, bool createAppDataSubdirs)
    {
        var sanitized = SanitizeSandboxId(sandboxId);
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-sandbox", $"{sanitized}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        if (createAppDataSubdirs)
        {
            System.IO.Directory.CreateDirectory(Path.Combine(tempDir, "appdata"));
            System.IO.Directory.CreateDirectory(Path.Combine(tempDir, "localappdata"));
        }

        return tempDir;
    }

    internal static void TryPurgeDirectory(string directory, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
        {
            return;
        }

        var log = logger ?? NullLogger.Instance;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (TryDeleteDirectoryOnce(directory, attempt == 4, log))
            {
                return;
            }

            WaitDelayMs(25 * (attempt + 1));
        }
    }

    internal static async ValueTask TryPurgeDirectoryAsync(string directory, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
        {
            return;
        }

        var log = logger ?? NullLogger.Instance;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (TryDeleteDirectoryOnce(directory, attempt == 4, log))
            {
                return;
            }

            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25 * (attempt + 1)));
            _ = await timer.WaitForNextTickAsync().ConfigureAwait(false);
        }
    }

    internal static void WaitDelayMs(int delayMs)
    {
        using var gate = new ManualResetEventSlim(false);
        _ = gate.Wait(delayMs);
    }

    private static bool TryDeleteDirectoryOnce(string directory, bool isFinalAttempt, ILogger log)
    {
        try
        {
            if (!System.IO.Directory.Exists(directory))
            {
                return true;
            }

            System.IO.Directory.Delete(directory, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (isFinalAttempt)
            {
                log.LogWarning(ex, "Could not recursively purge sandbox temp directory {TempDirectory}.", directory);
                return true;
            }

            return false;
        }
    }

    private static string SanitizeSandboxId(string sandboxId)
    {
        if (string.IsNullOrWhiteSpace(sandboxId))
        {
            return "sbx";
        }

        var sb = new StringBuilder(Math.Min(sandboxId.Length, 32));
        foreach (var ch in sandboxId)
        {
            if (sb.Length >= 32)
            {
                break;
            }

            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }

        return sb.Length > 0 ? sb.ToString() : "sbx";
    }
}
