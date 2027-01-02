using System.ComponentModel;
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
    ISparkProcessRunner processes,
    ISparkNodeMemoryReader memory,
    ISparkFileProbe files,
    TimeProvider? clock = null,
    ILogger<NvidiaSparkClusterService>? logger = null) : IDisposable
{
    public const string HttpClientName = "Nvidia.Software.Spark.Cluster";
    private const string HeadEngineContainer = "pgx-vllm-head";
    private const string WorkerEngineContainer = "pgx-vllm-worker";
    private static readonly TimeSpan WorkerMemCacheTtl = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ImageDigestTtl = TimeSpan.FromMinutes(1);

    private readonly NvidiaSparkOptions _opts = options.Value;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _museLock = new(1, 1);
    private readonly SemaphoreSlim _fluxLock = new(1, 1);
    private readonly SemaphoreSlim _workerMemLock = new(1, 1);

    private SparkNodeMemoryWire? _cachedWorkerMem;
    private DateTimeOffset _cachedWorkerMemAt = DateTimeOffset.MinValue;
    private readonly SwapRate _localSwap = new();
    private readonly SwapRate _workerSwap = new();
    private readonly Lock _digestLock = new();
    private Task<(string? Head, string? Worker)>? _digestRead;
    private DateTimeOffset _digestReadAt;
    private (string? Head, string? Worker) _digests;
    private DateTimeOffset _lastMuseUseUtc = DateTimeOffset.MinValue;
    private CancellationTokenSource? _idleCts;

    public NvidiaSparkOptions Options => _opts;
    public TimeProvider Clock => _clock;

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

    /// <summary>Null when the chat engine's metrics page does not answer.</summary>
    public async Task<SparkEngineWire?> ReadEngineAsync(CancellationToken ct)
    {
        var pageTask = ReadTextAsync(new Uri(_opts.VllmEndpoint, "/metrics"), ct);
        var versionTask = ReadTextAsync(new Uri(_opts.VllmEndpoint, "/version"), ct);
        await Task.WhenAll(pageTask, versionTask).ConfigureAwait(false);
        if (pageTask.Result is not { } page) { return null; }

        var (head, worker) = LastKnownImageDigests();
        return ParseEngineMetrics(page) with
        {
            Version = ParseVersion(versionTask.Result),
            ImageDigest = head,
            WorkerImageDigest = worker,
        };
    }

    public async Task<SparkClusterHealthWire> GetHealthAsync(string? hostHeader = null, CancellationToken ct = default)
    {
        var vllmTask = ProbeHttpAsync(new Uri(_opts.VllmEndpoint, "/v1/models"), ct);
        var llamaTask = ProbeHttpAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct);
        var ppTask = ProbeHttpAsync(ToHttpUri(_opts.PersonaPlexWsEndpoint), ct);
        var workerMemTask = ReadWorkerMemInfoCachedAsync(ct);

        await Task.WhenAll(vllmTask, llamaTask, ppTask, workerMemTask).ConfigureAwait(false);

        var pgx1 = _localSwap.Add(memory.ReadLocal(), _clock.GetUtcNow());
        var pgx2 = workerMemTask.Result;
        var totalGib = pgx1.TotalGib + (pgx2?.TotalGib ?? 0.0);
        var usedGib = pgx1.UsedGib + (pgx2?.UsedGib ?? 0.0);
        var swapGib = pgx1.SwapUsedGib + (pgx2?.SwapUsedGib ?? 0.0);

        var museReady = llamaTask.Result || HasOnDemandMuseAssets();
        var fluxReady = !string.IsNullOrWhiteSpace(_opts.SdCliPath) && (pgx2 is not null || files.Exists(_opts.SdCliPath));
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
            if (!files.Exists(composeFile))
            {
                composeFile = Path.Combine(_opts.ComposeDir, "docker-compose.yml");
            }
            if (!files.Exists(composeFile))
            {
                return false;
            }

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
                || (files.Exists(_opts.SdCliPath) && files.Exists(Path.Combine(_opts.FluxModelDir, "flux1-schnell-Q4_0.gguf")));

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
                : await processes.RunAsync(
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

    private async Task<string?> ReadTextAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var resp = await httpClientFactory.CreateClient(HttpClientName).GetAsync(uri, cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? ParseVersion(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) { return null; }
        try
        {
            return JsonSerializer.Deserialize(json, NvidiaSparkJsonContext.Default.SparkEngineVersionWire)?.Version;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Asking docker, and the worker over ssh, takes longer than a health answer may, so a read runs beside it.</summary>
    private (string? Head, string? Worker) LastKnownImageDigests()
    {
        lock (_digestLock)
        {
            var now = _clock.GetUtcNow();
            if (_digestRead is null || (_digestRead.IsCompleted && now - _digestReadAt >= ImageDigestTtl))
            {
                _digestRead = ReadImageDigestsAsync();
                _digestReadAt = now;
            }

            if (_digestRead.IsCompletedSuccessfully) { _digests = _digestRead.Result; }
            return _digests;
        }
    }

    private async Task<(string? Head, string? Worker)> ReadImageDigestsAsync()
    {
        var head = ReadImageDigestAsync("/bin/sh", ["-c", InspectImage(HeadEngineContainer)]);
        var worker = string.IsNullOrWhiteSpace(_opts.WorkerSshHost)
            ? Task.FromResult<string?>(null)
            : ReadImageDigestAsync(
                "ssh",
                ["-o", "BatchMode=yes", "-o", "ConnectTimeout=5", $"{_opts.WorkerSshUser}@{_opts.WorkerSshHost}", InspectImage(WorkerEngineContainer)]);
        return (await head.ConfigureAwait(false), await worker.ConfigureAwait(false));

        static string InspectImage(string container)
            => $"docker image inspect --format '{{{{join .RepoDigests \" \"}}}}' \"$(docker inspect --format '{{{{.Image}}}}' {container})\"";
    }

    private async Task<string?> ReadImageDigestAsync(string fileName, string[] args)
    {
        try
        {
            var res = await processes.RunAsync(fileName, args, TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            const string Mark = "@sha256:";
            var at = res.StdOut.IndexOf(Mark, StringComparison.Ordinal);
            if (res.ExitCode != 0 || at < 0) { return null; }

            var hex = res.StdOut.AsSpan(at + Mark.Length);
            return hex.Length >= 64 && !hex[..64].ContainsAnyExcept("0123456789abcdef") ? $"sha256:{hex[..64]}" : null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<SparkNodeMemoryWire?> ReadWorkerMemInfoCachedAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (_cachedWorkerMem is { } cached && now - _cachedWorkerMemAt < WorkerMemCacheTtl)
        {
            return Aged(cached);
        }

        await _workerMemLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = _clock.GetUtcNow();
            if (_cachedWorkerMem is { } hit && now - _cachedWorkerMemAt < WorkerMemCacheTtl)
            {
                return Aged(hit);
            }

            if (await memory.ReadWorkerAsync(ct).ConfigureAwait(false) is { } read)
            {
                _cachedWorkerMemAt = _clock.GetUtcNow();
                _cachedWorkerMem = _workerSwap.Add(read, _cachedWorkerMemAt);
            }

            return Aged(_cachedWorkerMem);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Aged(_cachedWorkerMem);
        }
        finally
        {
            _workerMemLock.Release();
        }

        // The last figures stay while the worker does not answer, so they say how old they are.
        SparkNodeMemoryWire? Aged(SparkNodeMemoryWire? last)
            => last is null ? null : last with { AgeSec = Math.Round(Math.Max(0, (_clock.GetUtcNow() - _cachedWorkerMemAt).TotalSeconds), 1) };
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
                    await processes.RunAsync("docker", ["stop", "pgx-muse-uncensored"], TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private bool HasOnDemandMuseAssets()
        => OperatingSystem.IsLinux()
        && files.Exists("/data/models/gguf/muse-glimmer-1.5-uncensored/Muse-Glimmer-1.5-30B-Uncensored-Q4_K_M.gguf")
        && files.Exists(Path.Combine(_opts.ComposeDir, "docker-compose.pgx1.yml"));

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

    public void Dispose()
    {
        _idleCts?.Cancel();
        _idleCts?.Dispose();
        _museLock.Dispose();
        _fluxLock.Dispose();
        _workerMemLock.Dispose();
    }

    /// <summary>Turns a node's swap counters, which count since it booted, into a rate between two reads.</summary>
    private sealed class SwapRate
    {
        private readonly Lock _gate = new();
        private SparkNodeMemoryWire? _last;
        private DateTimeOffset _lastAt;

        public SparkNodeMemoryWire Add(SparkNodeMemoryWire now, DateTimeOffset at)
        {
            lock (_gate)
            {
                var seconds = (at - _lastAt).TotalSeconds;
                if (_last is { } last && seconds < 1)
                {
                    return now with { SwapInMibPerSec = last.SwapInMibPerSec, SwapOutMibPerSec = last.SwapOutMibPerSec };
                }

                _lastAt = at;
                return _last = now with
                {
                    SwapInMibPerSec = PerSecond(_last?.SwappedInMib, now.SwappedInMib, seconds),
                    SwapOutMibPerSec = PerSecond(_last?.SwappedOutMib, now.SwappedOutMib, seconds),
                };
            }
        }

        /// <summary>No rate from one read, and none across a reboot, where the counter starts again.</summary>
        private static double? PerSecond(double? before, double? after, double seconds)
            => after >= before ? Math.Round((after.Value - before.Value) / seconds, 2) : null;
    }
}
