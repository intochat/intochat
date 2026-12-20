using System.Diagnostics;
using System.Text;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Cli;

public interface ICliExecutor
{
    Task<CliCommandResult> ExecuteAsync(CliCommandRequest request, CancellationToken ct = default);
}

public sealed class HostProcessCliExecutor(ILogger<HostProcessCliExecutor>? logger = null) : ICliExecutor
{
    private const int DefaultMaxOutputChars = 131_072;
    private const int MinTimeoutSeconds = 1;
    private const int MaxTimeoutSeconds = 600;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<HostProcessCliExecutor>.Instance;

    public async Task<CliCommandResult> ExecuteAsync(CliCommandRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Command);
        ValidateArguments(request.Arguments);

        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds);
        var maxChars = request.MaxOutputChars > 0 ? request.MaxOutputChars : DefaultMaxOutputChars;
        var processRequest = new HostProcessRequest(request.Command.Trim(), request.Arguments ?? [])
        {
            WorkingDirectory = string.IsNullOrWhiteSpace(request.WorkingDirectory) ? null : request.WorkingDirectory.Trim(),
            Timeout = TimeSpan.FromSeconds(timeoutSeconds),
            OutputEncoding = Encoding.UTF8,
            KillWithParent = true,
            StandardInput = request.StandardInput,
            RemoveVariables = ["SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS"],
        };

        var started = Stopwatch.GetTimestamp();
        var raw = await HostProcess.RunAsync(processRequest, ct, _logger).ConfigureAwait(false);
        var elapsedMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var (stdout, stdoutTruncated) = Truncate(raw.Output, maxChars);
        var (stderr, stderrTruncated) = Truncate(raw.Error, maxChars);

        return new CliCommandResult(
            request.Command.Trim(),
            raw.ExitCode,
            stdout,
            stderr,
            elapsedMs,
            stdoutTruncated || stderrTruncated);
    }

    private static void ValidateArguments(string[]? arguments)
    {
        if (arguments is null) { return; }
        foreach (var arg in arguments)
        {
            if (arg is null) { throw new ArgumentException("CLI arguments cannot contain null entries.", nameof(arguments)); }
        }
    }

    private static (string Text, bool Truncated) Truncate(string? value, int maxChars)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
        {
            return (value ?? string.Empty, false);
        }

        return (value[..maxChars], true);
    }
}
