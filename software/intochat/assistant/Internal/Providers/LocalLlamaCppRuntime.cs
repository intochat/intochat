using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Internal.Provisioning;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class LocalLlamaCppHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed record DiscoveredGgufModel(string Alias, string FullPath, long SizeBytes);

internal sealed class LocalLlamaCppRuntime(
    LocalLlamaCppHttpClient probeClient,
    IConfiguration? configuration = null,
    ILogger<LocalLlamaCppRuntime>? logger = null,
    LocalMemoryGovernor? memoryGovernor = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private Uri? _endpoint;
    private string _modelAlias = "local-gguf";

    public bool HasLocalAssets => TryDiscoverAssets(null, preferSmallest: false, out _, out _, out _);

    public bool HasServerBinary => TryFindServerExe(out _);

    public string PrimaryModelDirectory
    {
        get
        {
            var userHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
            var configuredHome = configuration?["IntoChatOS:Home"];
            var primaryHome = string.IsNullOrWhiteSpace(configuredHome) ? userHome : configuredHome.Trim();
            return configuration?["IntoChatOS:Software:intochat:assistant:Devices:LlamaCpp:ModelDirectory"]
                ?? Path.Combine(primaryHome, "models", "llama-cpp");
        }
    }

    public IReadOnlyList<DiscoveredGgufModel> DiscoverModels()
    {
        var userHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var configuredHome = configuration?["IntoChatOS:Home"];
        var primaryHome = string.IsNullOrWhiteSpace(configuredHome) ? userHome : configuredHome.Trim();

        var modelDirs = new[]
        {
            configuration?["IntoChatOS:Software:intochat:assistant:Devices:LlamaCpp:ModelDirectory"],
            Path.Combine(primaryHome, "models", "llama-cpp"),
            Path.Combine(userHome, "models", "llama-cpp"),
        };

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<DiscoveredGgufModel>();
        foreach (var dir in modelDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.gguf", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file).StartsWith("mmproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var full = Path.GetFullPath(file);
                if (!seenPaths.Add(full))
                {
                    continue;
                }

                var alias = Path.GetFileNameWithoutExtension(full);
                if (!seenAliases.Add(alias))
                {
                    continue;
                }

                var len = new FileInfo(full).Length;
                found.Add(new DiscoveredGgufModel(alias, full, len));
            }
        }

        return found.OrderByDescending(static m => m.SizeBytes).ToArray();
    }

    public async Task<(Uri BaseEndpoint, string ModelAlias)> EnsureStartedAsync(
        string? requestedModelAlias = null,
        bool preferSmallest = false,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!TryDiscoverAssets(requestedModelAlias, preferSmallest, out var serverExe, out var ggufPath, out var alias))
            {
                throw new NoProviderConfiguredException();
            }

            if (_process is { HasExited: false }
                && _endpoint is not null
                && string.Equals(_modelAlias, alias, StringComparison.OrdinalIgnoreCase))
            {
                if (await IsHealthyAsync(_endpoint, ct))
                {
                    return (_endpoint, _modelAlias);
                }

                StopProcessLocked();
            }

            if (memoryGovernor is not null)
            {
                var estimatedVram = new FileInfo(ggufPath).Exists ? new FileInfo(ggufPath).Length : 4L * 1024 * 1024 * 1024;
                await memoryGovernor.AcquireGpuSlotAsync(
                    new ModelId(alias),
                    estimatedVram,
                    _ =>
                    {
                        StopProcessLocked();
                        return ValueTask.CompletedTask;
                    },
                    ct);
            }

            var started = await TryLaunchAsync(serverExe, ggufPath, alias, useGpu: true, ct);
            if (!started)
            {
                logger?.LogWarning("Local llama-server GPU launch did not become healthy; retrying on CPU (-ngl 0).");
                started = await TryLaunchAsync(serverExe, ggufPath, alias, useGpu: false, ct);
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

    internal static string[] BuildLaunchArguments(
        string ggufPath,
        string alias,
        int port,
        Hardware hardware,
        int contextWindowTokens = 16_384)
    {
        var fileName = Path.GetFileName(ggufPath);
        var matchedSpec = ResolveCatalogSpec(alias, fileName);
        var fileInfo = new FileInfo(ggufPath);
        var weightsBytes = fileInfo.Exists ? fileInfo.Length : 4L * 1024 * 1024 * 1024;
        var spec = matchedSpec is not null
            ? matchedSpec with { Id = new ModelId(alias) }
            : new LlamaCppModelSpec(
                Id: new ModelId(alias),
                Weights: new LlamaCppAssetFile(fileName, new Uri("https://localhost/local.gguf"), weightsBytes, Sha256: null),
                Mmproj: null,
                IsSparseMoe: false,
                UsesLazyMmap: false,
                MaxContextTokens: 32_768);

        var mmprojPath = FindCompanionMmproj(ggufPath, matchedSpec);
        return LlamaCppModels.BuildServerArguments(
            spec,
            ggufPath,
            mmprojPath,
            port,
            Math.Max(16_384, contextWindowTokens),
            hardware);
    }

    private static LlamaCppModelSpec? ResolveCatalogSpec(string alias, string fileName)
    {
        if (LlamaCppModels.Catalog.TryGetValue(alias, out var direct))
        {
            return direct;
        }

        if (KnownModels.Find(alias) is { } known && LlamaCppModels.Catalog.TryGetValue(known.Id.Value, out var byKnown))
        {
            return byKnown;
        }

        return LlamaCppModels.Catalog.Values.FirstOrDefault(s =>
            string.Equals(s.Weights.FileName, fileName, StringComparison.OrdinalIgnoreCase));
    }

    private static string? FindCompanionMmproj(string ggufPath, LlamaCppModelSpec? spec)
    {
        var dir = Path.GetDirectoryName(ggufPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return null;
        }

        if (spec?.Mmproj is { FileName.Length: > 0 } mmprojSpec)
        {
            var exact = Path.Combine(dir, mmprojSpec.FileName);
            if (File.Exists(exact))
            {
                return exact;
            }
        }

        return Directory.EnumerateFiles(dir, "mmproj*.gguf", SearchOption.TopDirectoryOnly).FirstOrDefault();
    }

    private static Hardware BuildHardwareProfile(bool useGpu)
    {
        var totalRam = Math.Max(8L * 1024 * 1024 * 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        if (!useGpu)
        {
            return new Hardware(totalRam, 0L, [Accelerator.Cpu]);
        }

        if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return new Hardware(totalRam, 0L, [Accelerator.Metal]);
        }

        return new Hardware(totalRam, 16L * 1024 * 1024 * 1024, [Accelerator.Vulkan]);
    }

    private async Task<bool> TryLaunchAsync(string serverExe, string ggufPath, string alias, bool useGpu, CancellationToken ct)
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

        var hardware = BuildHardwareProfile(useGpu);
        var args = BuildLaunchArguments(ggufPath, alias, port, hardware, contextWindowTokens: 16_384);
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

    private bool TryFindServerExe(out string serverExePath)
    {
        serverExePath = string.Empty;
        var userHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var configuredHome = configuration?["IntoChatOS:Home"];
        var primaryHome = string.IsNullOrWhiteSpace(configuredHome) ? userHome : configuredHome.Trim();

        var binaryDirs = new[]
        {
            configuration?["IntoChatOS:Software:intochat:assistant:Devices:LlamaCpp:BinaryDirectory"],
            Path.Combine(primaryHome, "runtimes", "llama-cpp"),
            Path.Combine(userHome, "runtimes", "llama-cpp"),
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
                return true;
            }
        }

        return false;
    }

    private bool TryDiscoverAssets(string? requestedModelAlias, bool preferSmallest, out string serverExePath, out string ggufPath, out string modelAlias)
    {
        serverExePath = string.Empty;
        ggufPath = string.Empty;
        modelAlias = "local-gguf";

        if (!TryFindServerExe(out serverExePath))
        {
            return false;
        }

        var models = DiscoverModels();
        if (models.Count == 0)
        {
            return false;
        }

        DiscoveredGgufModel? selected = null;
        if (!string.IsNullOrWhiteSpace(requestedModelAlias)
            && !string.Equals(requestedModelAlias, "local", StringComparison.OrdinalIgnoreCase))
        {
            selected = models.FirstOrDefault(m =>
                string.Equals(m.Alias, requestedModelAlias, StringComparison.OrdinalIgnoreCase)
                || m.Alias.Contains(requestedModelAlias, StringComparison.OrdinalIgnoreCase));
        }

        selected ??= preferSmallest ? models[^1] : models[0];
        ggufPath = selected.FullPath;
        modelAlias = selected.Alias;
        return true;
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
