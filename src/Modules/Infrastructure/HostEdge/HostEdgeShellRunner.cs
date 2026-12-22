using System.ComponentModel;
using System.Text;
using IntoChat.OS.Access;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

internal static partial class HostEdgeShellRunner
{
    private const int MaxOutputChars = 20_000;
    private const int MaxTimeoutSeconds = 270;

    public static (HostProcessRequest Request, string ResolvedShell) BuildRequest(
        string command,
        string? shell,
        string workingDirectory,
        Dictionary<string, string>? environment,
        int timeoutSeconds)
    {
        var mode = ResolveShellMode(shell);
        var seconds = Math.Clamp(timeoutSeconds, 1, MaxTimeoutSeconds);
        var baseRequest = BuildModeRequest(command, mode) with
        {
            WorkingDirectory = workingDirectory,
            Environment = environment,
            Timeout = TimeSpan.FromSeconds(seconds),
        };
        return (baseRequest, mode);
    }

    public static async Task<ShellRunResult> RunAsync(
        string command,
        string? shell,
        string workingDirectory,
        Dictionary<string, string>? environment,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        var (request, resolvedShell) = BuildRequest(command, shell, workingDirectory, environment, timeoutSeconds);
        try
        {
            var result = await HostProcess.RunAsync(request, cancellationToken).ConfigureAwait(false);
            return new ShellRunResult(
                result.ExitCode, Clip(result.Output), Clip(result.Error),
                TimedOut: false, WorkId: null, ResolvedShell: resolvedShell, Backgrounded: false);
        }
        catch (TimeoutException ex)
        {
            return new ShellRunResult(
                -1, string.Empty, Clip(ex.Message),
                TimedOut: true, WorkId: null, ResolvedShell: resolvedShell, Backgrounded: false);
        }
    }

    public static async Task ExecuteBackgroundAsync(
        IOrchestrator? orchestrator,
        EdgeAuthority? edgeAuthority,
        Caller caller,
        string workId,
        string command,
        string shell,
        string directory,
        Dictionary<string, string>? environment,
        int timeoutSeconds,
        ILogger? logger)
    {
        using var scope = edgeAuthority?.Enter(caller);
        try
        {
            var result = await RunAsync(command, shell, directory, environment, timeoutSeconds, CancellationToken.None).ConfigureAwait(false);
            await ReportWorkResultAsync(orchestrator, result).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or Win32Exception)
        {
            if (logger is not null) { LogBackgroundFailed(logger, ex, workId); }
            if (orchestrator is not null) { _ = await orchestrator.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: ex.Message), CancellationToken.None).ConfigureAwait(false); }
        }
    }

    public static string ResolveShellMode(string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return NormalizeShellMode(requested);
        }

        string[] candidates = OperatingSystem.IsWindows()
            ? ["pwsh", "powershell", "cmd"]
            : ["bash", "zsh", "sh"];
        foreach (var candidate in candidates)
        {
            if (ExecutableLocator.TryResolve(candidate, out _))
            {
                return candidate;
            }
        }

        return OperatingSystem.IsWindows() ? "cmd" : "sh";
    }

    private static async Task ReportWorkResultAsync(IOrchestrator? orchestrator, ShellRunResult result)
    {
        if (orchestrator is null)
        {
            return;
        }

        if (result.ExitCode == 0 && !result.TimedOut)
        {
            _ = await orchestrator.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed), CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var detail = string.IsNullOrWhiteSpace(result.StandardError) ? $"Exit code {result.ExitCode}" : result.StandardError;
        _ = await orchestrator.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: detail), CancellationToken.None).ConfigureAwait(false);
    }

    private static string NormalizeShellMode(string requested)
        => requested.Trim().ToLowerInvariant() switch
        {
            "pwsh" => "pwsh",
            "powershell" => "powershell",
            "cmd" or "cmd.exe" => "cmd",
            "bash" => "bash",
            "zsh" => "zsh",
            "sh" => "sh",
            "exec" => "exec",
            var other => throw new ArgumentException($"Unsupported shell mode '{other}'. Use pwsh, powershell, cmd, bash, zsh, or exec.", nameof(requested)),
        };

    private static HostProcessRequest BuildModeRequest(string command, string mode)
        => mode switch
        {
            "exec" => BuildExecRequest(command),
            "pwsh" => new HostProcessRequest("pwsh", ["-NoProfile", "-NonInteractive", "-Command", command]),
            "powershell" => new HostProcessRequest("powershell", ["-NoProfile", "-NonInteractive", "-Command", command]),
            "cmd" => new HostProcessRequest("cmd.exe") { RawArguments = "/d /c " + command },
            "bash" => new HostProcessRequest("bash", ["-c", command]),
            "zsh" => new HostProcessRequest("zsh", ["-c", command]),
            _ => new HostProcessRequest("/bin/sh", ["-c", command]),
        };

    private static HostProcessRequest BuildExecRequest(string command)
    {
        var tokens = TokenizeCommandLine(command);
        if (tokens.Count == 0)
        {
            throw new ArgumentException("Executable command cannot be empty.", nameof(command));
        }

        var executable = ExecutableLocator.Resolve(tokens[0]);
        return new HostProcessRequest(executable, [.. tokens.Skip(1)]);
    }

    internal static List<string> TokenizeCommandLine(string command)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuote = '\0';
        for (var i = 0; i < command.Length; i++)
        {
            var ch = command[i];
            if (inQuote != '\0')
            {
                if (ch == inQuote) { inQuote = '\0'; }
                else { _ = current.Append(ch); }
                continue;
            }

            if (ch is '"' or '\'') { inQuote = ch; continue; }
            if (char.IsWhiteSpace(ch)) { FlushToken(tokens, current); continue; }
            _ = current.Append(ch);
        }

        FlushToken(tokens, current);
        return tokens;
    }

    private static void FlushToken(List<string> tokens, StringBuilder current)
    {
        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
            _ = current.Clear();
        }
    }

    private static string Clip(string text)
        => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background os.shell command '{WorkId}' failed.")]
    private static partial void LogBackgroundFailed(ILogger logger, Exception error, string workId);
}
