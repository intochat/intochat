using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Sandbox;

internal sealed class LocalSandboxProcessHost(
    IOptions<SandboxOptions> options,
    IHttpClientFactory httpClientFactory,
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
            var stderr = new System.Text.StringBuilder();
            proc.OutputDataReceived += static (_, _) => { };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (stderr) { stderr.AppendLine(e.Data); }
                }
            };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            await WaitForReadyAsync(proc, url, stderr, httpClientFactory, ct).ConfigureAwait(false);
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

    private static async Task WaitForReadyAsync(Process proc, string url, System.Text.StringBuilder stderr, IHttpClientFactory httpClientFactory, CancellationToken ct)
    {
        var http = httpClientFactory.CreateClient("SandboxWorker");
        var healthUri = new Uri($"{url}/healthz", UriKind.Absolute);
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            ct.ThrowIfCancellationRequested();
            if (proc.HasExited)
            {
                string errText;
                lock (stderr) { errText = stderr.ToString(); }
                throw new InvalidOperationException($"IntoChat.OS.Sandbox exited prematurely with code {proc.ExitCode}. {errText}");
            }

            try
            {
                using var resp = await http.GetAsync(healthUri, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Still binding Kestrel
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // Probe timeout
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        string timeoutErr;
        lock (stderr) { timeoutErr = stderr.ToString(); }
        throw new TimeoutException($"IntoChat.OS.Sandbox did not become ready at {healthUri} within 15s. {timeoutErr}");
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
