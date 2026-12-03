using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DigitalBrain.Log;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.LocalSetup;

public sealed class SystemProbeEnvironment : IProbeEnvironment
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(20);
    private readonly SocketsHttpHandler _http = new() { ConnectTimeout = TimeSpan.FromSeconds(3) };

    public bool IsWindows => OperatingSystem.IsWindows();

    public HttpMessageHandler Http => _http;

    // Fixed executables, argument list (no shell). Resolve the Windows batch launcher so its %~dp0 points at the SDK.
    public async Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (IsWindows && file == "flutter")
        {
            var launcher = (Env("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(directory => Path.Combine(directory.Trim('"'), "flutter.bat")).FirstOrDefault(File.Exists);
            file = launcher is null ? "flutter.bat" : Path.GetFullPath(launcher);
        }
        try
        {
            var result = await HostProcess.RunAsync(new HostProcessRequest(file, args)
            {
                Timeout = ProcessTimeout,
                OutputEncoding = Encoding.UTF8,
            }, cancellationToken).ConfigureAwait(false);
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
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<SystemProbeEnvironment>.Instance.LogSwallowed(exception, "probing drive free bytes");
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
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<SystemProbeEnvironment>.Instance.LogSwallowed(exception, "reading optional probe file");
            return null;
        }
    }
}
