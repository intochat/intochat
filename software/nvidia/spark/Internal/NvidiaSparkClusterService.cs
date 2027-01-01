using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nvidia.Software.Spark.Internal;

internal sealed class NvidiaSparkClusterService(
    IHttpClientFactory httpClientFactory,
    IOptions<NvidiaSparkOptions> options,
    TimeProvider? clock = null,
    ILogger<NvidiaSparkClusterService>? logger = null) : IDisposable
{
    public const string HttpClientName = "Nvidia.Software.Spark.Cluster";
    private static readonly TimeSpan WorkerMemCacheTtl = TimeSpan.FromSeconds(15);

    private readonly NvidiaSparkOptions _opts = options.Value;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _museLock = new(1, 1);
    private readonly SemaphoreSlim _fluxLock = new(1, 1);
    private readonly SemaphoreSlim _workerMemLock = new(1, 1);

    private SparkNodeMemoryWire? _cachedWorkerMem;
    private DateTimeOffset _cachedWorkerMemAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastMuseUseUtc = DateTimeOffset.MinValue;
    private CancellationTokenSource? _idleCts;

    public NvidiaSparkOptions Options => _opts;
    public TimeProvider Clock => _clock;

    public static SparkNodeMemoryWire ParseMemInfo(string rawMemInfo)
    {
        var map = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var line in rawMemInfo.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) { continue; }
            var key = line[..colon];
            var rest = line[(colon + 1)..].TrimStart();
            var space = rest.IndexOfAny([' ', '\t']);
            var numSlice = space > 0 ? rest[..space] : rest;
            if (long.TryParse(numSlice, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kib))
            {
                map[key] = kib;
            }
        }

        const double kibToGib = 1.0 / (1024.0 * 1024.0);
        var total = map.GetValueOrDefault("MemTotal") * kibToGib;
        var avail = map.GetValueOrDefault("MemAvailable") * kibToGib;
        var swapTotal = map.GetValueOrDefault("SwapTotal") * kibToGib;
        var swapFree = map.GetValueOrDefault("SwapFree") * kibToGib;
        return new SparkNodeMemoryWire(
            Math.Round(total, 1),
            Math.Round(Math.Max(0.0, total - avail), 1),
            Math.Round(avail, 1),
            Math.Round(Math.Max(0.0, swapTotal - swapFree), 2));
    }

    public SparkNodeMemoryWire ReadLocalMemInfo()
    {
        if (OperatingSystem.IsLinux() && File.Exists("/proc/meminfo"))
        {
            return ParseMemInfo(File.ReadAllText("/proc/meminfo"));
        }

        return new SparkNodeMemoryWire(0, 0, 0, 0);
    }

    public async Task<SparkClusterHealthWire> GetHealthAsync(string? hostHeader = null, CancellationToken ct = default)
    {
        var vllmTask = ProbeHttpAsync(new Uri(_opts.VllmEndpoint, "/v1/models"), ct);
        var llamaTask = ProbeHttpAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct);
        var ppTask = ProbeHttpAsync(ToHttpUri(_opts.PersonaPlexWsEndpoint), ct);
        var workerMemTask = ReadWorkerMemInfoCachedAsync(ct);

        await Task.WhenAll(vllmTask, llamaTask, ppTask, workerMemTask).ConfigureAwait(false);

        var pgx1 = ReadLocalMemInfo();
        var pgx2 = workerMemTask.Result;
        var totalGib = pgx1.TotalGib + (pgx2?.TotalGib ?? 0.0);
        var usedGib = pgx1.UsedGib + (pgx2?.UsedGib ?? 0.0);
        var swapGib = pgx1.SwapUsedGib + (pgx2?.SwapUsedGib ?? 0.0);

        var museReady = llamaTask.Result || HasOnDemandMuseAssets();
        var fluxReady = !string.IsNullOrWhiteSpace(_opts.SdCliPath) && (pgx2 is not null || File.Exists(_opts.SdCliPath));
        var backends = new SparkBackendsStatusWire(
            DeepSeekV4Flash: vllmTask.Result,
            MuseGlimmerUncensored: museReady,
            PersonaPlex7b: ppTask.Result,
            FluxSchnell: fluxReady);

        var up = (backends.DeepSeekV4Flash ? 1 : 0)
            + (backends.MuseGlimmerUncensored ? 1 : 0)
            + (backends.PersonaPlex7b ? 1 : 0)
            + (backends.FluxSchnell ? 1 : 0);

        var memLabel = pgx2 is not null
            ? $"{usedGib:0}/{totalGib:0} GiB UMA"
            : $"{pgx1.UsedGib:0}/{pgx1.TotalGib:0} GiB pgx-1";
        var summary = $"2x PGX Spark · {memLabel} · {up}/4 ready";
        var voiceWs = ppTask.Result ? ResolveVoiceWsUrl(hostHeader) : null;

        return new SparkClusterHealthWire(
            up > 0 ? "ok" : "degraded",
            summary,
            pgx1,
            pgx2,
            Math.Round(swapGib, 2),
            backends,
            voiceWs);
    }

    public async Task<SparkModelsResponseWire> GetModelsAsync(string? hostHeader = null, CancellationToken ct = default)
    {
        var health = await GetHealthAsync(hostHeader, ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow().ToUnixTimeSeconds();
        var list = new List<SparkModelWire>(8);

        if (health.Backends.DeepSeekV4Flash)
        {
            list.Add(new SparkModelWire("deepseek-v4-flash", "model", now, "nvidia-pgx-tp2", ["chat", "tools", "reasoning"]));
            list.Add(new SparkModelWire("intochat/auto", "model", now, "intochat-spark", ["chat", "tools", "reasoning"]));
            list.Add(new SparkModelWire("intochat/deep", "model", now, "intochat-spark", ["chat", "tools", "reasoning"]));
        }

        if (health.Backends.MuseGlimmerUncensored)
        {
            list.Add(new SparkModelWire("muse-glimmer-1.5-uncensored", "model", now, "pgx-1-llamacpp", ["chat", "vision", "tools", "uncensored"]));
            list.Add(new SparkModelWire("intochat/uncensored", "model", now, "intochat-spark", ["chat", "vision", "tools", "uncensored"]));
            list.Add(new SparkModelWire("intochat/vision", "model", now, "intochat-spark", ["chat", "vision", "tools", "uncensored"]));
        }

        if (health.Backends.FluxSchnell)
        {
            list.Add(new SparkModelWire("flux-schnell", "model", now, "pgx-2-sdcpp", ["image_generation"]));
        }

        if (health.Backends.PersonaPlex7b && health.VoiceWsUrl is { } ws)
        {
            list.Add(new SparkModelWire("nvidia/personaplex-7b-v1", "model", now, "pgx-2-personaplex", ["voice_to_voice", "audio_in", "audio_out"], ws));
        }

        return new SparkModelsResponseWire("list", [.. list], health.VoiceWsUrl);
    }

    public async Task<bool> EnsureMuseRunningAsync(CancellationToken ct)
    {
        TouchMuseUsage();
        if (await ProbeHttpAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false))
        {
            return true;
        }

        await _museLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await ProbeHttpAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false))
            {
                TouchMuseUsage();
                return true;
            }

            var composeFile = Path.Combine(_opts.ComposeDir, "docker-compose.pgx1.yml");
            if (!File.Exists(composeFile))
            {
                composeFile = Path.Combine(_opts.ComposeDir, "docker-compose.yml");
            }
            if (!File.Exists(composeFile))
            {
                return false;
            }

            var start = await RunProcessAsync(
                "docker",
                ["compose", "-f", composeFile, "--profile", "on-demand", "up", "-d", "llamacpp-muse"],
                TimeSpan.FromSeconds(30),
                ct).ConfigureAwait(false);

            if (start.ExitCode != 0)
            {
                logger?.LogWarning("Failed starting on-demand llamacpp-muse ({Code}): {Err}", start.ExitCode, start.StdErr);
                return false;
            }

            for (var i = 0; i < 120 && !ct.IsCancellationRequested; i++)
            {
                if (await ProbeHttpAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false))
                {
                    TouchMuseUsage();
                    return true;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), _clock, ct).ConfigureAwait(false);
            }

            return false;
        }
        finally
        {
            _museLock.Release();
        }
    }

    public async Task<string> GenerateImageBase64Async(string prompt, int width, int height, int steps, CancellationToken ct)
    {
        var w = Math.Clamp(width / 16 * 16, 256, 1536);
        var h = Math.Clamp(height / 16 * 16, 256, 1536);
        var s = Math.Clamp(steps, 1, 12);
        var promptB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(prompt));
        var outFile = $"/tmp/flux-{Guid.NewGuid():N}.png";

        var remoteCmd = string.Join(" && ",
            $"PROMPT=$(printf %s '{promptB64}' | base64 -d)",
            $"'{_opts.SdCliPath}' --diffusion-model '{_opts.FluxModelDir}/flux1-schnell-Q4_0.gguf' " +
            $"--vae '{_opts.FluxModelDir}/ae.safetensors' " +
            $"--clip_l '{_opts.FluxModelDir}/clip_l.safetensors' " +
            $"--t5xxl '{_opts.FluxModelDir}/t5xxl_fp8_e4m3fn.safetensors' " +
            $"-p \"$PROMPT\" -W {w} -H {h} --cfg-scale 1.0 --steps {s} --sampling-method euler " +
            $"--offload-to-cpu --clip-on-cpu --vae-tiling --flash-attn auto -o '{outFile}' 1>&2",
            $"base64 -w0 '{outFile}'",
            $"rm -f '{outFile}'");

        await _fluxLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var runLocally = IsLoopbackHost(_opts.WorkerSshHost)
                || (File.Exists(_opts.SdCliPath) && File.Exists(Path.Combine(_opts.FluxModelDir, "flux1-schnell-Q4_0.gguf")));

            if (runLocally && OperatingSystem.IsLinux())
            {
                await _museLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await RunProcessAsync("docker", ["stop", "pgx-muse-uncensored"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
                }
                finally
                {
                    _museLock.Release();
                }
            }

            var res = runLocally
                ? await RunProcessAsync("/bin/bash", ["-c", remoteCmd], TimeSpan.FromSeconds(180), ct).ConfigureAwait(false)
                : await RunProcessAsync(
                    "ssh",
                    ["-o", "BatchMode=yes", "-o", "ConnectTimeout=5", $"{_opts.WorkerSshUser}@{_opts.WorkerSshHost}", remoteCmd],
                    TimeSpan.FromSeconds(180),
                    ct).ConfigureAwait(false);

            if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.StdOut))
            {
                throw new InvalidOperationException($"sd-cli failed ({res.ExitCode}): {res.StdErr}");
            }

            return res.StdOut.Trim();
        }
        finally
        {
            _fluxLock.Release();
        }
    }

    public string ResolveLanHost(string? hostHeader = null)
    {
        if (!string.IsNullOrWhiteSpace(hostHeader))
        {
            return hostHeader;
        }

        if (!string.IsNullOrWhiteSpace(_opts.PublicHost))
        {
            return $"{_opts.PublicHost.Trim()}:{_opts.PublicPort}";
        }

        try
        {
            using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.Connect("8.8.8.8", 80);
            if (sock.LocalEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address))
            {
                return $"{ep.Address}:{_opts.PublicPort}";
            }
        }
        catch (SocketException)
        {
        }

        return $"127.0.0.1:{_opts.PublicPort}";
    }

    public string ResolveVoiceWsUrl(string? hostHeader = null)
        => $"ws://{ResolveLanHost(hostHeader)}/v1/voice/ws";

    public string ResolveGatewayUrl(string? hostHeader = null)
        => $"http://{ResolveLanHost(hostHeader)}/v1";

    private async Task<bool> ProbeHttpAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var resp = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.UpgradeRequired;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task<SparkNodeMemoryWire?> ReadWorkerMemInfoCachedAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(_opts.WorkerSshHost))
        {
            return null;
        }

        var now = _clock.GetUtcNow();
        if (_cachedWorkerMem is { } cached && now - _cachedWorkerMemAt < WorkerMemCacheTtl)
        {
            return cached;
        }

        await _workerMemLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = _clock.GetUtcNow();
            if (_cachedWorkerMem is { } hit && now - _cachedWorkerMemAt < WorkerMemCacheTtl)
            {
                return hit;
            }

            var res = await RunProcessAsync(
                "ssh",
                ["-o", "BatchMode=yes", "-o", "ConnectTimeout=2", $"{_opts.WorkerSshUser}@{_opts.WorkerSshHost}", "cat /proc/meminfo"],
                TimeSpan.FromSeconds(3),
                ct).ConfigureAwait(false);

            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut))
            {
                var parsed = ParseMemInfo(res.StdOut);
                _cachedWorkerMem = parsed;
                _cachedWorkerMemAt = _clock.GetUtcNow();
                return parsed;
            }

            return _cachedWorkerMem;
        }
        finally
        {
            _workerMemLock.Release();
        }
    }

    private void TouchMuseUsage()
    {
        _lastMuseUseUtc = _clock.GetUtcNow();
        if (_opts.MuseIdleTimeoutSeconds <= 0)
        {
            return;
        }

        var old = Interlocked.Exchange(ref _idleCts, new CancellationTokenSource());
        old?.Cancel();
        old?.Dispose();
        var token = _idleCts!.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_opts.MuseIdleTimeoutSeconds), _clock, token).ConfigureAwait(false);
                if (_clock.GetUtcNow() - _lastMuseUseUtc >= TimeSpan.FromSeconds(_opts.MuseIdleTimeoutSeconds))
                {
                    await RunProcessAsync("docker", ["stop", "pgx-muse-uncensored"], TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private bool HasOnDemandMuseAssets()
        => OperatingSystem.IsLinux()
        && File.Exists("/data/models/gguf/muse-glimmer-1.5-uncensored/Muse-Glimmer-1.5-30B-Uncensored-Q4_K_M.gguf")
        && File.Exists(Path.Combine(_opts.ComposeDir, "docker-compose.pgx1.yml"));

    private static Uri ToHttpUri(Uri wsUri)
    {
        var builder = new UriBuilder(wsUri);
        if (builder.Scheme.Equals("ws", StringComparison.OrdinalIgnoreCase)) { builder.Scheme = "http"; }
        else if (builder.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase)) { builder.Scheme = "https"; }
        builder.Path = "/";
        builder.Query = string.Empty;
        return builder.Uri;
    }

    private static bool IsLoopbackHost(string host)
        => string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);

    private readonly record struct ProcessResult(int ExitCode, string StdOut, string StdErr);

    private static async Task<ProcessResult> RunProcessAsync(string fileName, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args) { psi.ArgumentList.Add(arg); }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }

        return new ProcessResult(proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
    }

    public void Dispose()
    {
        _idleCts?.Cancel();
        _idleCts?.Dispose();
        _museLock.Dispose();
        _fluxLock.Dispose();
        _workerMemLock.Dispose();
    }
}
