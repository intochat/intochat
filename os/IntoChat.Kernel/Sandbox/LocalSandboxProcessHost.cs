using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Sandbox;

internal sealed class LocalSandboxProcessHost(
    IOptions<SandboxOptions> options,
    ILogger<LocalSandboxProcessHost> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private string? _workerUrl;
    private string? _enrollKey;

    public async Task<(string WorkerUrl, string? EnrollKey)> EnsureWorkerAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.Value.Url))
        {
            return (options.Value.Url.Trim().TrimEnd('/'), options.Value.EnrollKey);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_process is { HasExited: false } && _workerUrl is not null)
            {
                return (_workerUrl, _enrollKey);
            }

            var sandboxDll = ResolveSandboxAssemblyPath()
                ?? throw new InvalidOperationException("IntoChat.OS.Sandbox.dll not found and IntoChatOS:Sandbox:Url is not configured.");
            var port = AllocateFreePort();
            var url = $"http://127.0.0.1:{port}";
            var key = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

            var psi = new ProcessStartInfo("dotnet", $"\"{sandboxDll}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.Environment["ASPNETCORE_URLS"] = url;
            psi.Environment["IntoChatOS__Sandbox__EnrollKey"] = key;

            var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start IntoChat.OS.Sandbox process.");
            _process = proc;
            _workerUrl = url;
            _enrollKey = key;
            logger.LogInformation("Started managed local IntoChat.OS.Sandbox on {Url} (pid={Pid}).", url, proc.Id);
            return (url, key);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_process is { HasExited: false } proc)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* best-effort teardown */ }
                proc.Dispose();
            }

            _process = null;
            _workerUrl = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private static string? ResolveSandboxAssemblyPath()
    {
        var baseDir = AppContext.BaseDirectory;
        var direct = Path.Combine(baseDir, "IntoChat.OS.Sandbox.dll");
        if (File.Exists(direct)) { return direct; }

        for (var dir = new DirectoryInfo(baseDir); dir is not null; dir = dir.Parent)
        {
            foreach (var cfg in new[] { "release", "debug" })
            {
                var candidate = Path.Combine(dir.FullName, "artifacts", "bin", "IntoChat.Sandbox", cfg, "IntoChat.OS.Sandbox.dll");
                if (File.Exists(candidate)) { return candidate; }
            }
        }

        return null;
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
