using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Release.Devices;

public abstract partial class MobileDeviceProvisionerBase(ILogger logger)
{
    protected ILogger Logger { get; } = logger;

    protected async Task<(int ExitCode, string StdOut, string StdErr)> RunCliAsync(
        string command,
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await HostProcess.RunAsync(
                new HostProcessRequest(command, args) { Timeout = timeout },
                cancellationToken,
                Logger).ConfigureAwait(false);
            return (result.ExitCode, result.Output, result.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCliCommandFailed(Logger, ex, command);
            return (-1, string.Empty, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed running mobile device CLI '{Command}'.")]
    private static partial void WarnCliCommandFailed(ILogger logger, Exception exception, string command);
}
