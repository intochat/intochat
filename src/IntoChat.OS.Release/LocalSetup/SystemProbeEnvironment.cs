using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Text;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.LocalSetup;

public sealed partial class SystemProbeEnvironment(ILogger<SystemProbeEnvironment>? logger = null) : IProbeEnvironment
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(20);
    private static readonly SocketsHttpHandler SharedHandler = new() { ConnectTimeout = TimeSpan.FromSeconds(3) };
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SystemProbeEnvironment>.Instance;

    public bool IsWindows => OperatingSystem.IsWindows();

    public HttpMessageHandler Http => SharedHandler;

    public async Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        try
        {
            var result = await HostProcess.RunAsync(new HostProcessRequest(file, args)
            {
                Timeout = ProcessTimeout,
                OutputEncoding = Encoding.UTF8,
            }, cancellationToken, _logger).ConfigureAwait(false);
            return new ProcessResult(result.ExitCode, Encoding.UTF8.GetBytes(result.Output), result.Error);
        }
        catch (TimeoutException)
        {
            return new ProcessResult(-1, [], "timed out");
        }
        catch (Win32Exception)
        {
            return new ProcessResult(ProcessResult.NotFound, [], "not found");
        }
    }

    public long? FreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            WarnProbingDriveFreeBytes(_logger, exception);
            return null;
        }
    }

    public bool CanBind(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public string? Env(string name) => Environment.GetEnvironmentVariable(name);

    public string? ReadFile(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            WarnReadingOptionalProbeFile(_logger, exception);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "probing drive free bytes")]
    private static partial void WarnProbingDriveFreeBytes(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading optional probe file")]
    private static partial void WarnReadingOptionalProbeFile(ILogger logger, Exception exception);
}
