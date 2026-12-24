using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Host.Execution;

public static partial class HostProcess
{
    private static readonly TimeSpan DrainAfterKill = TimeSpan.FromSeconds(2);

    public static async Task<HostProcessResult> RunAsync(
        HostProcessRequest request,
        CancellationToken cancellationToken = default,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var log = logger ?? NullLogger.Instance;
        using var process = new Process { StartInfo = CreateStartInfo(request, redirect: !request.InheritConsole) };
        if (!process.Start())
        {
            throw new InvalidOperationException($"'{request.FileName}' did not start.");
        }

        AssignKillWithParentIfRequested(process, request, log);
        request.OnStarted?.Invoke(process.Id, process.StartTime);

        var (output, error) = StartOutputDrains(process, request);
        await WaitForCompletionOrKillAsync(process, request, output, error, cancellationToken, log).ConfigureAwait(false);
        return new HostProcessResult(
            process.ExitCode,
            await output.ConfigureAwait(false),
            await error.ConfigureAwait(false));
    }

    public static async Task<HostProcessResult> RunCheckedAsync(
        HostProcessRequest request,
        CancellationToken cancellationToken = default,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var effective = request.InheritConsole
            ? request with
            {
                InheritConsole = false,
                OnOutputLine = ComposeLineHandler(Console.Out.WriteLine, request.OnOutputLine),
                OnErrorLine = ComposeLineHandler(Console.Error.WriteLine, request.OnErrorLine),
            }
            : request;

        var result = await RunAsync(effective, cancellationToken, logger).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw BuildFailureException(request, result);
        }

        return result;
    }

    public static HostProcessResult Run(HostProcessRequest request)
        => Run(request, logger: null);

    public static HostProcessResult Run(HostProcessRequest request, ILogger? logger)
        => Task.Run(() => RunAsync(request, CancellationToken.None, logger)).GetAwaiter().GetResult();

    public static Process Start(HostProcessRequest request, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var process = new Process { StartInfo = CreateStartInfo(request, redirect: !request.InheritConsole) };
        if (!process.Start()) { throw new InvalidOperationException($"'{request.FileName}' did not start."); }
        AssignKillWithParentIfRequested(process, request, logger ?? NullLogger.Instance);
        return process;
    }

    public static int Detach(HostProcessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var process = Process.Start(CreateStartInfo(request, redirect: false))
            ?? throw new InvalidOperationException($"'{request.FileName}' did not start.");
        return process.Id;
    }

    private static void AssignKillWithParentIfRequested(Process process, HostProcessRequest request, ILogger log)
    {
        if (!request.KillWithParent || !OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            KillWithParentJob.Assign(process);
        }
        catch (Win32Exception)
        {
            KillTree(process, log);
            throw;
        }
    }

    private static (Task<string> Output, Task<string> Error) StartOutputDrains(
        Process process,
        HostProcessRequest request)
    {
        if (request.InheritConsole)
        {
            return (Task.FromResult(string.Empty), Task.FromResult(string.Empty));
        }

        if (request.StandardInput is { Length: > 0 } stdinText)
        {
            _ = WriteAndCloseInputAsync(process, stdinText);
        }
        else
        {
            process.StandardInput.Close();
        }
        return (
            Drain(process.StandardOutput, request.OnOutputLine, request.KeepOutput),
            Drain(process.StandardError, request.OnErrorLine, request.KeepOutput));
    }

    private static async Task WriteAndCloseInputAsync(Process process, string text)
    {
        try
        {
            await process.StandardInput.WriteAsync(text.AsMemory()).ConfigureAwait(false);
            await process.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            try { process.StandardInput.Close(); } catch (ObjectDisposedException) { }
        }
    }

    private static async Task WaitForCompletionOrKillAsync(
        Process process,
        HostProcessRequest request,
        Task<string> output,
        Task<string> error,
        CancellationToken cancellationToken,
        ILogger log)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (request.Timeout is { } timeout)
        {
            deadline.CancelAfter(timeout);
        }

        try
        {
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree(process, log);
            await TryDrainAfterKillAsync(output, error, request.FileName, log).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                $"'{request.FileName}' ran longer than {request.Timeout!.Value.TotalSeconds:0.#}s and was terminated with its process tree.");
        }
    }

    private static async Task TryDrainAfterKillAsync(
        Task<string> output,
        Task<string> error,
        string fileName,
        ILogger log)
    {
        try
        {
            await Task.WhenAll(output, error).WaitAsync(DrainAfterKill, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception drain) when (drain is TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            LogDrainSwallowed(log, drain, fileName);
        }
    }

    private static InvalidOperationException BuildFailureException(HostProcessRequest request, HostProcessResult result)
    {
        var commandText = request.RawArguments is not null
            ? $"{request.FileName} {request.RawArguments}"
            : request.Arguments is { Count: > 0 } args
                ? $"{request.FileName} {string.Join(' ', args)}"
                : request.FileName;
        var tail = TailLines(result.Detail, maxLines: 40);
        var suffix = string.IsNullOrWhiteSpace(tail) ? string.Empty : $"\n{tail}";
        return new InvalidOperationException($"Command '{commandText}' failed with exit code {result.ExitCode}.{suffix}");
    }

    private static Action<string> ComposeLineHandler(Action<string> primary, Action<string>? secondary)
        => secondary is null
            ? primary
            : line =>
            {
                primary(line);
                secondary(line);
            };

    private static async Task<string> Drain(StreamReader reader, Action<string>? onLine, bool keep)
    {
        if (onLine is null && keep)
        {
            return await reader.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var text = new StringBuilder();
        while (await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
        {
            if (keep)
            {
                text.Append(line).Append('\n');
            }

            onLine?.Invoke(line);
        }

        return text.ToString();
    }

    private static void KillTree(Process process, ILogger logger)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception kill) when (kill is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            Warn_terminating_an_exited_child_process_(logger, kill);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure draining '{FileName}' after terminating it.")]
    private static partial void LogDrainSwallowed(ILogger logger, Exception drain, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "terminating an exited child process tree")]
    private static partial void Warn_terminating_an_exited_child_process_(ILogger logger, Exception exception);
}
