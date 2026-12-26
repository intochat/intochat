using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class LocalLlamaCppHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class LocalLlamaCppRuntime(
    LocalLlamaCppHttpClient probeClient,
    IConfiguration? configuration = null,
    ILogger<LocalLlamaCppRuntime>? logger = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private Uri? _endpoint;
    private string _modelAlias = "local-gguf";

    public bool HasLocalAssets => TryDiscoverAssets(out _, out _, out _);

    public async Task<(Uri BaseEndpoint, string ModelAlias)> EnsureStartedAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_process is { HasExited: false } && _endpoint is not null)
            {
                if (await IsHealthyAsync(_endpoint, ct))
                {
                    return (_endpoint, _modelAlias);
                }

                StopProcessLocked();
            }

            if (!TryDiscoverAssets(out var serverExe, out var ggufPath, out var alias))
            {
                throw new NoProviderConfiguredException();
            }

            var started = await TryLaunchAsync(serverExe, ggufPath, alias, gpuLayers: 999, ct);
            if (!started)
            {
                logger?.LogWarning("Local llama-server GPU launch did not become healthy; retrying on CPU (-ngl 0).");
                started = await TryLaunchAsync(serverExe, ggufPath, alias, gpuLayers: 0, ct);
            }

            if (!started || _endpoint is null)
            {
                throw new InvalidOperationException($"Local llama-server failed to start with model '{Path.GetFileName(ggufPath)}'.");
            }

            return (_endpoint, _modelAlias);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> TryLaunchAsync(string serverExe, string ggufPath, string alias, int gpuLayers, CancellationToken ct)
    {
        StopProcessLocked();

        var port = AllocateLoopbackPort();
        var psi = new ProcessStartInfo(serverExe)
        {
            WorkingDirectory = Path.GetDirectoryName(serverExe) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        string[] args =
        [
            "-m", ggufPath,
            "--alias", alias,
            "--host", "127.0.0.1",
            "--port", port.ToString(CultureInfo.InvariantCulture),
            "-c", "8192",
            "-ngl", gpuLayers.ToString(CultureInfo.InvariantCulture),
            "--jinja",
            "--no-warmup",
            "-np", "1",
        ];
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        var proc = Process.Start(psi);
        if (proc is null)
        {
            return false;
        }

        proc.OutputDataReceived += static (_, _) => { };
        proc.ErrorDataReceived += static (_, _) => { };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        _process = proc;
        _endpoint = new Uri($"http://127.0.0.1:{port}/v1/");
        _modelAlias = alias;

        var healthUri = new Uri($"http://127.0.0.1:{port}/health");
        for (var attempt = 0; attempt < 180; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (proc.HasExited)
            {
                StopProcessLocked();
                return false;
            }

            try
            {
                using var resp = await probeClient.Http.GetAsync(healthUri, ct);
                if (resp.IsSuccessStatusCode)
                {
                    logger?.LogInformation("Local llama-server ready on {Endpoint} with model '{Alias}'.", _endpoint, alias);
                    return true;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
            }

            await Task.Delay(350, ct);
        }

        StopProcessLocked();
        return false;
    }

    private async Task<bool> IsHealthyAsync(Uri v1Endpoint, CancellationToken ct)
    {
        try
        {
            var healthUri = new Uri(v1Endpoint, "/health");
            using var resp = await probeClient.Http.GetAsync(healthUri, ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    private bool TryDiscoverAssets(out string serverExePath, out string ggufPath, out string modelAlias)
    {
        serverExePath = string.Empty;
        ggufPath = string.Empty;
        modelAlias = "local-gguf";

        var userHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var configuredHome = configuration?["IntoChatOS:Home"];
        var primaryHome = string.IsNullOrWhiteSpace(configuredHome) ? userHome : configuredHome.Trim();

        var binaryDirs = new[]
        {
            configuration?["IntoChatOS:Software:intochat:assistant:Devices:LlamaCpp:BinaryDirectory"],
            Path.Combine(primaryHome, "runtimes", "llama-cpp"),
            Path.Combine(userHome, "runtimes", "llama-cpp"),
        };

        var modelDirs = new[]
        {
            configuration?["IntoChatOS:Software:intochat:assistant:Devices:LlamaCpp:ModelDirectory"],
            Path.Combine(primaryHome, "models", "llama-cpp"),
            Path.Combine(userHome, "models", "llama-cpp"),
        };

        var exeName = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        foreach (var dir in binaryDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            var found = Directory.EnumerateFiles(dir, exeName, SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(found))
            {
                serverExePath = found;
                break;
            }
        }

        if (string.IsNullOrEmpty(serverExePath))
        {
            return false;
        }

        foreach (var dir in modelDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            var found = Directory.EnumerateFiles(dir, "*.gguf", SearchOption.AllDirectories)
                .Where(static p => !Path.GetFileName(p).StartsWith("mmproj", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static p => new FileInfo(p).Length)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(found))
            {
                ggufPath = found;
                modelAlias = Path.GetFileNameWithoutExtension(found);
                return true;
            }
        }

        return false;
    }

    private static int AllocateLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private void StopProcessLocked()
    {
        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    _ = _process.WaitForExit(3000);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
            finally
            {
                _process.Dispose();
                _process = null;
            }
        }

        _endpoint = null;
    }

    public ValueTask DisposeAsync()
    {
        StopProcessLocked();
        _gate.Dispose();
        return ValueTask.CompletedTask;
    }
}
