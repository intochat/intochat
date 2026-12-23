using System.Collections.Concurrent;
using System.Diagnostics;
using IntoChat.Host.Execution;
using IntoChat.Host.Http;

namespace IntoChat.Kernel.Sandbox;

internal sealed class LocalWorkerSession : IAsyncDisposable
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(15);

    private readonly Process _process;
    private readonly string _workingDirectory;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TaskCompletionSource<string> _listeningTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<string> _recentOutput = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _stdoutTask;
    private readonly Task _stderrTask;
    private int _disposed;

    private LocalWorkerSession(Process process, string workingDirectory, string enrollKey, ILogger logger, TimeProvider timeProvider)
    {
        _process = process;
        _workingDirectory = workingDirectory;
        EnrollKey = enrollKey;
        _logger = logger;
        _timeProvider = timeProvider;
        _stdoutTask = Task.Run(() => ReadStreamLoopAsync(_process.StandardOutput, isStdout: true, _cts.Token));
        _stderrTask = Task.Run(() => ReadStreamLoopAsync(_process.StandardError, isStdout: false, _cts.Token));
    }

    public string EnrollKey { get; }
    public string WorkerUrl { get; private set; } = string.Empty;
    public string WorkingDirectory => _workingDirectory;
    public bool HasExited => _process.HasExited;

    public static async Task<LocalWorkerSession> StartAsync(
        string assemblyPath, string contractsDirectory, string enrollKey, string? kernelCallbackUrl,
        ILogger logger, TimeProvider timeProvider, CancellationToken cancellationToken,
        IReadOnlyList<string>? workspaceRoots = null)
    {
        var sandboxId = "sandbox-" + Guid.NewGuid().ToString("N")[..12];
        var sessionWorkingDirectory = Path.Combine(Path.GetTempPath(), "intochat-sandbox", sandboxId);
        _ = Directory.CreateDirectory(sessionWorkingDirectory);
        LocalWorkerSession? worker = null;
        try
        {
            var command = SandboxBwrapLaunchBuilder.ResolveLaunchCommand(assemblyPath, contractsDirectory);
            var request = SandboxBwrapLaunchBuilder.BuildProcessRequest(command, assemblyPath, contractsDirectory, sessionWorkingDirectory, enrollKey, kernelCallbackUrl, workspaceRoots: workspaceRoots);
            var process = HostProcess.Start(request, logger);
            logger.LogInformation("Started local IntoChat.Worker (PID={ProcessId}, SandboxId={SandboxId}).", process.Id, sandboxId);
            worker = new LocalWorkerSession(process, sessionWorkingDirectory, enrollKey, logger, timeProvider);
            using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            startupCts.CancelAfter(StartupTimeout);
            worker.WorkerUrl = await worker._listeningTcs.Task.WaitAsync(startupCts.Token).ConfigureAwait(false);
            return worker;
        }
        catch
        {
            if (worker is not null) { await worker.DisposeAsync().ConfigureAwait(false); }
            else { await TryDeleteWorkingDirectoryAsync(sessionWorkingDirectory, logger, timeProvider).ConfigureAwait(false); }
            throw;
        }
    }

    private async Task ReadStreamLoopAsync(StreamReader reader, bool isStdout, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null) { break; }
                if (string.IsNullOrWhiteSpace(line)) { continue; }
                RecordLine(line);
                if (isStdout && TryExtractListeningUrl(line, out var listeningUrl)) { _ = _listeningTcs.TrySetResult(listeningUrl); }
            }
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested) { _ = ex; }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { _logger.LogDebug(error, "Local sandbox worker output reader stopped."); }
        finally { CompleteListeningOnExit(isStdout); }
    }

    private void CompleteListeningOnExit(bool isStdout)
    {
        if (!isStdout || _listeningTcs.Task.IsCompleted) { return; }
        var tail = string.Join(" | ", _recentOutput);
        var exitCode = _process.HasExited ? _process.ExitCode : -1;
        var message = string.IsNullOrWhiteSpace(tail)
            ? $"Local IntoChat.Worker exited before listening (exitCode={exitCode})."
            : $"Local IntoChat.Worker exited before listening (exitCode={exitCode}): {tail}";
        _ = _listeningTcs.TrySetException(new InvalidOperationException(message));
    }

    private void RecordLine(string line)
    {
        _recentOutput.Enqueue(line);
        while (_recentOutput.Count > 12) { _ = _recentOutput.TryDequeue(out _); }
        _logger.LogDebug("[LocalSandbox] {Line}", line);
    }

    private static bool TryExtractListeningUrl(string line, out string url)
    {
        const string marker = "SANDBOX_LISTENING=";
        const string kestrelPrefix = "Now listening on: ";
        var trimmed = line.Trim();
        if (trimmed.StartsWith(marker, StringComparison.Ordinal))
        {
            return TryParseListeningCandidate(trimmed[marker.Length..], out url);
        }

        var kestrelIdx = trimmed.IndexOf(kestrelPrefix, StringComparison.OrdinalIgnoreCase);
        if (kestrelIdx >= 0)
        {
            return TryParseListeningCandidate(trimmed[(kestrelIdx + kestrelPrefix.Length)..], out url);
        }

        url = string.Empty;
        return false;
    }

    private static bool TryParseListeningCandidate(string rawCandidate, out string url)
    {
        var candidate = rawCandidate.Trim().TrimEnd('/');
        if (UnixSocketReadinessProbe.TryExtractSocketPath(candidate, out var sock))
        {
            url = UnixSocketReadinessProbe.ToUnixUri(sock);
            return true;
        }

        if (Uri.TryCreate(candidate, UriKind.Absolute, out _))
        {
            url = NormalizeLoopback(candidate);
            return true;
        }

        url = string.Empty;
        return false;
    }

    private static string NormalizeLoopback(string rawUrl)
        => rawUrl.Replace("://0.0.0.0:", "://127.0.0.1:", StringComparison.Ordinal)
            .Replace("://[::]:", "://127.0.0.1:", StringComparison.Ordinal)
            .Replace("://+:", "://127.0.0.1:", StringComparison.Ordinal)
            .Replace("://*:", "://127.0.0.1:", StringComparison.Ordinal);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
        _ = _listeningTcs.TrySetCanceled();
        await _cts.CancelAsync().ConfigureAwait(false);
        TryKillSession();
        await WaitForStreamReadersAsync().ConfigureAwait(false);
        _process.Dispose();
        await TryDeleteWorkingDirectoryAsync(_workingDirectory, _logger, _timeProvider).ConfigureAwait(false);
        _cts.Dispose();
    }

    private void TryKillSession()
    {
        if (HasExited) { return; }
        try { _process.Kill(entireProcessTree: true); }
        catch (Exception killError) when (killError is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { _logger.LogDebug(killError, "Kill during local sandbox worker shutdown."); }
    }

    private async Task WaitForStreamReadersAsync()
    {
        try { await Task.WhenAll(_stdoutTask, _stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException) { _logger.LogDebug(error, "Waiting on local sandbox worker stream readers during dispose."); }
    }

    private static async ValueTask TryDeleteWorkingDirectoryAsync(string directory, ILogger logger, TimeProvider timeProvider)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) { return; }
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); }
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 4) { logger.LogWarning(ex, "Could not recursively delete local sandbox working directory {WorkingDirectory}.", directory); return; }
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), timeProvider).ConfigureAwait(false);
            }
        }
    }
}
