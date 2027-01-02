using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nvidia.Software.Spark.Internal;

internal sealed class NvidiaSparkClusterService(
    IHttpClientFactory httpClientFactory,
    IOptions<NvidiaSparkOptions> options,
    ISparkProcessRunner processes,
    ISparkFileProbe files,
    TimeProvider? clock = null,
    ILogger<NvidiaSparkClusterService>? logger = null) : IDisposable
{
    public const string HttpClientName = "Nvidia.Software.Spark.Cluster";
    private const string MuseModelFile = "/data/models/gguf/muse-glimmer-1.5-uncensored/Muse-Glimmer-1.5-30B-Uncensored-Q4_K_M.gguf";
    private const string FluxModelFile = "flux1-schnell-Q4_0.gguf";
    private const string FluxVaeFile = "ae.safetensors";
    private const string FluxClipFile = "clip_l.safetensors";
    private const string FluxTextFile = "t5xxl_fp8_e4m3fn.safetensors";
    private static readonly TimeSpan ProbeLimit = TimeSpan.FromSeconds(5);

    private readonly NvidiaSparkOptions _opts = options.Value;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _museLock = new(1, 1);
    private readonly SemaphoreSlim _fluxLock = new(1, 1);

    private volatile bool _museIsStarting;
    private DateTimeOffset _lastMuseUseUtc = DateTimeOffset.MinValue;
    private CancellationTokenSource? _idleCts;

    public NvidiaSparkOptions Options => _opts;
    public TimeProvider Clock => _clock;

    /// <summary>A request has started Muse and waits for it.</summary>
    public bool MuseIsStarting => _museIsStarting;

    /// <summary>
    /// Reads the text of <c>/proc/meminfo</c>. The text may go on with <c>/proc/vmstat</c>, <c>/proc/pressure/memory</c>
    /// and a <c>pagesize</c> line; what is not there stays null.
    /// </summary>
    public static SparkNodeMemoryWire ParseMemInfo(string rawMemInfo)
    {
        var map = new Dictionary<string, long>(StringComparer.Ordinal);
        double? pressureSome = null;
        double? pressureFull = null;
        foreach (var line in rawMemInfo.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (words is ["pswpin" or "pswpout" or "pagesize", var count]
                    && long.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    map[words[0]] = number;
                }
                else if (words is ["some" or "full", var avg10, ..]
                    && avg10.StartsWith("avg10=", StringComparison.Ordinal)
                    && double.TryParse(avg10["avg10=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                {
                    if (words[0] == "some") { pressureSome = percent; } else { pressureFull = percent; }
                }

                continue;
            }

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
            Math.Round(Math.Max(0.0, swapTotal - swapFree), 2),
            SwappedMib("pswpin"),
            SwappedMib("pswpout"),
            PressureSomeAvg10: pressureSome,
            PressureFullAvg10: pressureFull);

        double? SwappedMib(string counter)
            => map.TryGetValue(counter, out var pages) && map.TryGetValue("pagesize", out var pageSize)
                ? Math.Round(pages * (pageSize / (1024.0 * 1024.0)), 1)
                : null;
    }

    /// <summary>Reads the engine's Prometheus page. Counts are added up over the engine's series; cache use is the fullest one.</summary>
    public static SparkEngineWire ParseEngineMetrics(string page)
    {
        var found = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var raw in page.Split('\n'))
        {
            var line = raw.AsSpan().Trim();
            if (!line.StartsWith("vllm:", StringComparison.Ordinal)) { continue; }

            var nameEnd = line.IndexOfAny('{', ' ');
            if (nameEnd < 0) { continue; }
            var name = line[..nameEnd].ToString();
            var rest = line[nameEnd..];
            if (rest[0] == '{')
            {
                var labelsEnd = EndOfLabels(rest);
                if (labelsEnd < 0) { continue; }
                rest = rest[(labelsEnd + 1)..];
            }

            // A timestamp may follow the value.
            rest = rest.TrimStart();
            var valueEnd = rest.IndexOf(' ');
            if (!double.TryParse(valueEnd < 0 ? rest : rest[..valueEnd], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !double.IsFinite(value))
            {
                continue;
            }

            found[name] = !found.TryGetValue(name, out var before) ? value
                : name == "vllm:kv_cache_usage_perc" ? Math.Max(before, value)
                : before + value;
        }

        return new SparkEngineWire(
            Count("vllm:spec_decode_num_drafts_total"),
            Count("vllm:spec_decode_num_draft_tokens_total"),
            Count("vllm:spec_decode_num_accepted_tokens_total"),
            Count("vllm:spec_decode_num_verified_tokens_total") ?? Count("vllm:spec_decode_num_verified_tokens_per_pos_total"),
            (int?)Count("vllm:num_requests_running"),
            (int?)Count("vllm:num_requests_waiting"),
            found.TryGetValue("vllm:kv_cache_usage_perc", out var use) ? Math.Round(use, 4) : null);

        long? Count(string name) => found.TryGetValue(name, out var value) ? (long)Math.Round(value) : null;
    }

    /// <summary>A label value is quoted and may hold a brace or an escaped quote.</summary>
    private static int EndOfLabels(ReadOnlySpan<char> text)
    {
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (quoted && text[i] == '\\') { i++; }
            else if (text[i] == '"') { quoted = !quoted; }
            else if (!quoted && text[i] == '}') { return i; }
        }

        return -1;
    }

    public async Task<bool> EnsureMuseRunningAsync(CancellationToken ct)
    {
        TouchMuseUsage();
        if (await ProbeAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false) is HttpStatusCode.OK)
        {
            return true;
        }

        await _museLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await ProbeAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false) is HttpStatusCode.OK)
            {
                TouchMuseUsage();
                return true;
            }

            if (FindComposeFile() is not { } composeFile) { return false; }

            _museIsStarting = true;
            var start = await processes.RunAsync(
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
                if (await ProbeAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false) is HttpStatusCode.OK)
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
            _museIsStarting = false;
            _museLock.Release();
        }
    }

    /// <summary>Muse can be started for a request: its model and the compose file that starts it are on this machine.</summary>
    public bool HasMuseFiles() => files.Exists(MuseModelFile) && FindComposeFile() is not null;

    private string? FindComposeFile()
        => new[] { "docker-compose.pgx1.yml", "docker-compose.yml" }
            .Select(name => Path.Combine(_opts.ComposeDir, name))
            .FirstOrDefault(files.Exists);

    public async Task<string> GenerateImageBase64Async(string prompt, int width, int height, int steps, CancellationToken ct)
    {
        var w = Math.Clamp(width / 16 * 16, 256, 1536);
        var h = Math.Clamp(height / 16 * 16, 256, 1536);
        var s = Math.Clamp(steps, 1, 12);
        var promptB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(prompt));
        var outFile = $"/tmp/flux-{Guid.NewGuid():N}.png";

        var remoteCmd = string.Join(" && ",
            $"PROMPT=$(printf %s '{promptB64}' | base64 -d)",
            $"'{_opts.SdCliPath}' --diffusion-model '{_opts.FluxModelDir}/{FluxModelFile}' " +
            $"--vae '{_opts.FluxModelDir}/{FluxVaeFile}' " +
            $"--clip_l '{_opts.FluxModelDir}/{FluxClipFile}' " +
            $"--t5xxl '{_opts.FluxModelDir}/{FluxTextFile}' " +
            $"-p \"$PROMPT\" -W {w} -H {h} --cfg-scale 1.0 --steps {s} --sampling-method euler " +
            $"--offload-to-cpu --clip-on-cpu --vae-tiling --flash-attn auto -o '{outFile}' 1>&2",
            $"base64 -w0 '{outFile}'",
            $"rm -f '{outFile}'");

        await _fluxLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var runLocally = ImagesRunHere();
            if (runLocally && OperatingSystem.IsLinux())
            {
                await _museLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await processes.RunAsync("docker", ["stop", "pgx-muse-uncensored"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
                }
                finally
                {
                    _museLock.Release();
                }
            }

            var res = runLocally
                ? await processes.RunAsync("/bin/bash", ["-c", remoteCmd], TimeSpan.FromSeconds(180), ct).ConfigureAwait(false)
                : await RunOnWorkerAsync(remoteCmd, TimeSpan.FromSeconds(180), ct).ConfigureAwait(false);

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

    /// <summary>Looks for the image tool and all its model files on the machine where an image job would run.</summary>
    public async Task<SparkBackendState> FindImageFilesAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_opts.SdCliPath) || string.IsNullOrWhiteSpace(_opts.FluxModelDir)) { return SparkBackendState.NotConfigured; }

        string[] models = [.. new[] { FluxModelFile, FluxVaeFile, FluxClipFile, FluxTextFile }.Select(file => $"{_opts.FluxModelDir}/{file}")];
        if (ImagesRunHere())
        {
            return files.Exists(_opts.SdCliPath) && models.All(files.Exists) ? SparkBackendState.OnDemand : SparkBackendState.NotConfigured;
        }

        if (string.IsNullOrWhiteSpace(_opts.WorkerSshHost)) { return SparkBackendState.NotConfigured; }

        try
        {
            var look = await RunOnWorkerAsync(
                string.Join(" && ", models.Select(static model => $"test -f '{model}'").Prepend($"test -x '{_opts.SdCliPath}'")),
                TimeSpan.FromSeconds(10),
                ct).ConfigureAwait(false);

            // "test" answers 1 for a file that is not there. Any other number comes from ssh, which did not get there.
            return look.ExitCode switch
            {
                0 => SparkBackendState.OnDemand,
                1 => SparkBackendState.NotConfigured,
                _ => SparkBackendState.Down,
            };
        }
        catch (Exception ex) when (IsFailedRun(ex) && !ct.IsCancellationRequested)
        {
            return SparkBackendState.Down;
        }
    }

    private bool ImagesRunHere()
        => IsLoopbackHost(_opts.WorkerSshHost)
        || (files.Exists(_opts.SdCliPath) && files.Exists($"{_opts.FluxModelDir}/{FluxModelFile}"));

    public Task<SparkProcessResult> RunOnWorkerAsync(string command, TimeSpan limit, CancellationToken ct)
        => processes.RunAsync(
            "ssh",
            ["-o", "BatchMode=yes", "-o", "ConnectTimeout=5", $"{_opts.WorkerSshUser}@{_opts.WorkerSshHost}", command],
            limit,
            ct);

    /// <summary>The program is not there, could not be started, or passed its limit.</summary>
    public static bool IsFailedRun(Exception ex) => ex is Win32Exception or InvalidOperationException or IOException or OperationCanceledException;

    /// <summary>Null when nothing answers within the limit.</summary>
    public async Task<HttpStatusCode?> ProbeAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var limit = new CancellationTokenSource(ProbeLimit, _clock);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
            using var resp = await httpClientFactory.CreateClient(HttpClientName).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return resp.StatusCode;
        }
        catch (Exception ex) when (IsFailedRequest(ex) && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Null when nothing answers within the limit, or the answer is an error.</summary>
    public async Task<string?> ReadTextAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var limit = new CancellationTokenSource(ProbeLimit, _clock);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
            using var resp = await httpClientFactory.CreateClient(HttpClientName).GetAsync(uri, cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (IsFailedRequest(ex) && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static bool IsFailedRequest(Exception ex) => ex is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException;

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
                    await processes.RunAsync("docker", ["stop", "pgx-muse-uncensored"], TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private static bool IsLoopbackHost(string host)
        => string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _idleCts?.Cancel();
        _idleCts?.Dispose();
        _museLock.Dispose();
        _fluxLock.Dispose();
    }
}
