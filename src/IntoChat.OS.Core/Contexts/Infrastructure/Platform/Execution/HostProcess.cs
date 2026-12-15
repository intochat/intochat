using System.Collections;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Host.Execution;

/// <summary>One child process to run through <see cref="HostProcess"/>.</summary>
/// <param name="FileName">The executable, resolved on <c>PATH</c> when not rooted.</param>
/// <param name="Arguments">Arguments passed as an argv list, each quoted for the platform.</param>
public sealed partial record HostProcessRequest(string FileName, IReadOnlyList<string>? Arguments = null)
{
    /// <summary>A verbatim command line used instead of <see cref="Arguments"/>, for shells such as <c>cmd.exe /c</c> that parse their own.</summary>
    public string? RawArguments { get; init; }

    public string? WorkingDirectory { get; init; }

    /// <summary>Variables set on the child after the parent environment has been scrubbed.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>Parent variables removed from the child in addition to <see cref="ChildEnvironmentPolicy"/>.</summary>
    public IReadOnlyList<string> RemoveVariables { get; init; } = [];

    /// <summary>
    /// Parent variables the child needs even though the policy blocks them, as exact names or <c>PREFIX*</c> patterns.
    /// Host custody secrets are never forwarded (<see cref="ChildEnvironmentPolicy.IsNeverForwarded"/>).
    /// </summary>
    public IReadOnlyList<string> Forward { get; init; } = [];

    /// <summary>The child is killed (with its tree) and <see cref="TimeoutException"/> is thrown when it runs longer.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>True lets the child write to this process's console instead of capturing its output.</summary>
    public bool InheritConsole { get; init; }

    /// <summary>The encoding of the child's output streams; the platform default when null.</summary>
    public Encoding? OutputEncoding { get; init; }

    /// <summary>Called for each standard-output line as it arrives; the line is still captured.</summary>
    public Action<string>? OnOutputLine { get; init; }

    /// <summary>Called for each standard-error line as it arrives; the line is still captured.</summary>
    public Action<string>? OnErrorLine { get; init; }

    /// <summary>False keeps a long-lived child's streamed lines out of <see cref="HostProcessResult"/>, so its output never piles up in memory.</summary>
    public bool KeepOutput { get; init; } = true;

    /// <summary>
    /// True ties the child to this process: on Windows it joins a kill-on-close job, so it dies however this process ends.
    /// Elsewhere the caller keeps its own record (a pid file) to clear a survivor on the next start.
    /// </summary>
    public bool KillWithParent { get; init; }

    /// <summary>Called with the child's process id and start time as soon as it runs.</summary>
    public Action<int, DateTime>? OnStarted { get; init; }

    public bool CreateNoWindow { get; init; } = true;
}

/// <summary>What a child process exited with and wrote.</summary>
public sealed partial record HostProcessResult(int ExitCode, string Output, string Error)
{
    /// <summary>Standard error when it has text, otherwise standard output, trimmed.</summary>
    public string Detail => string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();
}

/// <summary>
/// The one way an OS process starts a short-lived child. Every child gets a parent environment scrubbed by
/// <see cref="ChildEnvironmentPolicy"/>, has standard output and error drained concurrently (no pipe deadlock),
/// closed standard input, and is killed with its whole process tree on cancellation or timeout.
/// Long-lived confined children go through <see cref="IConfinedProcessRunner"/> instead.
/// </summary>
public static partial class HostProcess
{
    private static readonly TimeSpan DrainAfterKill = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Runs the child to exit. Throws <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/>
    /// fires, <see cref="TimeoutException"/> when <see cref="HostProcessRequest.Timeout"/> elapses, and
    /// <see cref="System.ComponentModel.Win32Exception"/> when the executable cannot be started.
    /// </summary>
    public static async Task<HostProcessResult> RunAsync(HostProcessRequest request, CancellationToken cancellationToken = default, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var log = logger ?? NullLogger.Instance;
        using var process = new Process { StartInfo = CreateStartInfo(request, redirect: !request.InheritConsole) };
        if (!process.Start())
        {
            throw new InvalidOperationException($"'{request.FileName}' did not start.");
        }

        if (request.KillWithParent && OperatingSystem.IsWindows())
        {
            try { KillWithParentJob.Assign(process); }
            catch (System.ComponentModel.Win32Exception)
            {
                KillTree(process, log);
                throw;
            }
        }

        request.OnStarted?.Invoke(process.Id, process.StartTime);

        Task<string> output, error;
        if (request.InheritConsole)
        {
            output = error = Task.FromResult(string.Empty);
        }
        else
        {
            process.StandardInput.Close();
            output = Drain(process.StandardOutput, request.OnOutputLine, request.KeepOutput);
            error = Drain(process.StandardError, request.OnErrorLine, request.KeepOutput);
        }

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
            try
            {
                await Task.WhenAll(output, error).WaitAsync(DrainAfterKill, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception drain) when (drain is TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                // The killed tree may hold the pipes open a little longer; its output is not needed.
                LogDrainSwallowed(log, drain, request.FileName);
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"'{request.FileName}' ran longer than {request.Timeout!.Value.TotalSeconds:0.#}s and was terminated with its process tree.");
        }

        return new HostProcessResult(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
    }

    /// <summary>
    /// Runs the child to exit and throws <see cref="InvalidOperationException"/> with the captured error/output tail
    /// when it exits non-zero. When <see cref="HostProcessRequest.InheritConsole"/> is true, output and error lines
    /// stream live to <see cref="Console.Out"/> / <see cref="Console.Error"/> while remaining captured for diagnostics.
    /// </summary>
    public static async Task<HostProcessResult> RunCheckedAsync(HostProcessRequest request, CancellationToken cancellationToken = default, ILogger? logger = null)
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
            var commandText = request.RawArguments is not null
                ? $"{request.FileName} {request.RawArguments}"
                : request.Arguments is { Count: > 0 } args
                    ? $"{request.FileName} {string.Join(' ', args)}"
                    : request.FileName;
            var tail = TailLines(result.Detail, maxLines: 40);
            var suffix = string.IsNullOrWhiteSpace(tail) ? string.Empty : $"\n{tail}";
            throw new InvalidOperationException($"Command '{commandText}' failed with exit code {result.ExitCode}.{suffix}");
        }

        return result;
    }

    private static Action<string> ComposeLineHandler(Action<string> primary, Action<string>? secondary)
        => secondary is null
            ? primary
            : line =>
            {
                primary(line);
                secondary(line);
            };

    private static string TailLines(string text, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return lines.Length <= maxLines
            ? text.Trim()
            : string.Join('\n', lines[^maxLines..]).Trim();
    }

    /// <summary>Runs the child to exit from synchronous code (startup probes); see <see cref="RunAsync"/>.</summary>
    public static HostProcessResult Run(HostProcessRequest request)
        => Run(request, logger: null);

    /// <summary>Runs the child to exit from synchronous code (startup probes); see <see cref="RunAsync"/>.</summary>
    public static HostProcessResult Run(HostProcessRequest request, ILogger? logger)
        => Task.Run(() => RunAsync(request, CancellationToken.None, logger)).GetAwaiter().GetResult();

    /// <summary>
    /// Starts a child that outlives the caller: it gets a console of its own, so the console signal that stops the
    /// caller (Aspire stopping the silo) never reaches it. Answers the process id.
    /// </summary>
    public static int Detach(HostProcessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var process = Process.Start(CreateStartInfo(request, redirect: false))
            ?? throw new InvalidOperationException($"'{request.FileName}' did not start.");
        return process.Id;
    }

    private static ProcessStartInfo CreateStartInfo(HostProcessRequest request, bool redirect)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        var resolvedFile = ExecutableLocator.Resolve(request.FileName);
        var info = new ProcessStartInfo(resolvedFile)
        {
            UseShellExecute = false,
            CreateNoWindow = request.CreateNoWindow,
            RedirectStandardInput = redirect,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
        };
        if (redirect && request.OutputEncoding is { } encoding)
        {
            info.StandardOutputEncoding = encoding;
            info.StandardErrorEncoding = encoding;
        }
        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
        {
            info.WorkingDirectory = request.WorkingDirectory;
        }
        if (request.RawArguments is not null)
        {
            info.Arguments = request.RawArguments;
        }
        else
        {
            foreach (var argument in request.Arguments ?? [])
            {
                info.ArgumentList.Add(argument);
            }
        }

        ChildEnvironmentPolicy.Scrub(info);
        foreach (var name in request.RemoveVariables)
        {
            info.Environment.Remove(name);
        }
        if (request.Forward.Count > 0)
        {
            foreach (DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string name && entry.Value is string value
                    && !ChildEnvironmentPolicy.IsNeverForwarded(name) && Matches(request.Forward, name))
                {
                    info.Environment[name] = value;
                }
            }
        }
        foreach (var (name, value) in request.Environment ?? new Dictionary<string, string>())
        {
            info.Environment[name] = value;
        }
        return info;
    }

    private static bool Matches(IReadOnlyList<string> patterns, string name)
    {
        foreach (var pattern in patterns)
        {
            var matched = pattern.EndsWith('*')
                ? name.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
                : string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase);
            if (matched)
            {
                return true;
            }
        }
        return false;
    }

    private static async Task<string> Drain(StreamReader reader, Action<string>? onLine, bool keep)
    {
        if (onLine is null && keep)
        {
            return await reader.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var text = new StringBuilder();
        while (await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
        {
            if (keep) { text.Append(line).Append('\n'); }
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
        catch (Exception kill) when (kill is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // The child exited between the deadline and the kill.
            Warn_terminating_an_exited_child_process_(logger, kill);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure draining '{FileName}' after terminating it.")]
    private static partial void LogDrainSwallowed(ILogger logger, Exception drain, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "terminating an exited child process tree")]
    private static partial void Warn_terminating_an_exited_child_process_(ILogger logger, Exception exception);
}

/// <summary>The injectable face of <see cref="HostProcess"/>, for collaborators whose facts replace the real child.</summary>
public interface IProcessRunner
{
    Task<HostProcessResult> RunAsync(string file, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct);

    /// <summary>See <see cref="HostProcess.Detach"/>.</summary>
    int Detach(string file, string[] args, string workingDirectory);
}

/// <summary>The <see cref="IProcessRunner"/> that starts real children through <see cref="HostProcess"/>.</summary>
public sealed partial class SystemProcessRunner(ILogger<SystemProcessRunner>? logger = null) : IProcessRunner
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SystemProcessRunner>.Instance;

    public Task<HostProcessResult> RunAsync(string file, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
        => HostProcess.RunAsync(new HostProcessRequest(file, args) { WorkingDirectory = workingDirectory, Environment = environment }, ct, _logger);

    public int Detach(string file, string[] args, string workingDirectory)
        => HostProcess.Detach(new HostProcessRequest(file, args) { WorkingDirectory = workingDirectory });
}
