using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Nvidia.Software.Spark.Internal;

/// <summary>
/// What the gateway knows about the cluster. It asks the engines and the machines in the background and keeps the last answers.
/// Every status answer is made from these and waits for nothing.
/// </summary>
internal sealed class SparkStatusCache(
    NvidiaSparkClusterService cluster,
    SparkClusterIdentity identity,
    ISparkProcessRunner processes,
    ISparkNodeMemoryReader memory,
    ILogger<SparkStatusCache>? logger = null) : BackgroundService
{
    public static readonly TimeSpan EnginesEvery = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan WorkerMemoryEvery = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan FilesAndImagesEvery = TimeSpan.FromMinutes(1);

    /// <summary>A chat engine that has not answered this long after its container started does not start any more.</summary>
    public static readonly TimeSpan ChatStartLimit = TimeSpan.FromMinutes(30);

    private const string HeadEngineContainer = "pgx-vllm-head";
    private const string WorkerEngineContainer = "pgx-vllm-worker";

    // The part after the plus sign is the commit, which the version does not need.
    private static readonly string? s_gatewayVersion = typeof(SparkStatusCache).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];

    private readonly NvidiaSparkOptions _opts = cluster.Options;
    private readonly TimeProvider _clock = cluster.Clock;
    private readonly SwapRate _headSwap = new();
    private readonly SwapRate _workerSwap = new();

    // Each field has one background loop that replaces it, and any number of readers.
    private volatile ChatReading? _chat;
    private volatile SparkBackendWire? _muse;
    private volatile SparkBackendWire? _voice;
    private volatile SparkBackendWire? _images;
    private volatile MemoryReading? _head;
    private volatile MemoryReading? _worker;
    private volatile ImageDigests _digests = new(null, null);
    private DateTimeOffset _chatAnsweredAt = DateTimeOffset.MinValue;

    /// <summary>Null when no public host is set. A guess, or the name a caller used, could send the next caller elsewhere.</summary>
    public string? GatewayUrl => PublicUrl("http", "/v1");

    private string? VoiceWsUrl => PublicUrl("ws", "/v1/voice/ws");

    public SparkClusterHealthWire GetHealth()
    {
        var (now, chat, head, worker) = (_clock.GetUtcNow(), _chat, _head, _worker);
        var (states, canServe) = Backends(chat);
        return new SparkClusterHealthWire(
            StatusOf(states),
            SummaryOf(states),
            head?.Memory ?? new SparkNodeMemoryWire(0, 0, 0, 0),
            Aged(worker, now),
            Math.Round((head?.Memory.SwapUsedGib ?? 0) + (worker?.Memory.SwapUsedGib ?? 0), 2),
            canServe,
            canServe.PersonaPlex7b ? VoiceWsUrl : null,
            EngineOf(chat),
            states,
            AgeOf(chat, head, now));
    }

    public SparkClusterStatusWire GetStatus()
    {
        var (now, chat, head) = (_clock.GetUtcNow(), _chat, _head);
        var (states, canServe) = Backends(chat);
        return new SparkClusterStatusWire(
            _opts.ClusterName,
            identity.Id,
            s_gatewayVersion,
            GatewayUrl,
            canServe.PersonaPlex7b ? VoiceWsUrl : null,
            StatusOf(states),
            SummaryOf(states),
            new SparkBackendsWire(
                new SparkBackendWire(states.DeepSeekV4Flash, chat?.ContextLength),
                new SparkBackendWire(states.MuseGlimmerUncensored, _muse?.ContextLength),
                new SparkBackendWire(states.PersonaPlex7b),
                new SparkBackendWire(states.FluxSchnell)),
            head?.Memory,
            Aged(_worker, now),
            EngineOf(chat),
            AgeOf(chat, head, now));
    }

    public SparkDiscoveryBeaconWire GetBeacon()
    {
        var (states, canServe) = Backends(_chat);
        return new SparkDiscoveryBeaconWire(
            "intochat-pgx-spark",
            GatewayUrl,
            VoiceWsUrl,
            SummaryOf(states),
            canServe,
            StatusOf(states),
            _opts.ClusterName,
            identity.Id);
    }

    public SparkModelsResponseWire GetModels()
    {
        var (_, canServe) = Backends(_chat);
        var voiceWsUrl = canServe.PersonaPlex7b ? VoiceWsUrl : null;
        var now = _clock.GetUtcNow().ToUnixTimeSeconds();
        var list = new List<SparkModelWire>(8);

        if (canServe.DeepSeekV4Flash)
        {
            list.Add(new SparkModelWire("deepseek-v4-flash", "model", now, "nvidia-pgx-tp2", ["chat", "tools", "reasoning"]));
            list.Add(new SparkModelWire("intochat/auto", "model", now, "intochat-spark", ["chat", "tools", "reasoning"]));
            list.Add(new SparkModelWire("intochat/deep", "model", now, "intochat-spark", ["chat", "tools", "reasoning"]));
        }

        if (canServe.MuseGlimmerUncensored)
        {
            list.Add(new SparkModelWire("muse-glimmer-1.5-uncensored", "model", now, "pgx-1-llamacpp", ["chat", "vision", "tools", "uncensored"]));
            list.Add(new SparkModelWire("intochat/uncensored", "model", now, "intochat-spark", ["chat", "vision", "tools", "uncensored"]));
            list.Add(new SparkModelWire("intochat/vision", "model", now, "intochat-spark", ["chat", "vision", "tools", "uncensored"]));
        }

        if (canServe.FluxSchnell)
        {
            list.Add(new SparkModelWire("flux-schnell", "model", now, "pgx-2-sdcpp", ["image_generation"]));
        }

        if (canServe.PersonaPlex7b)
        {
            list.Add(new SparkModelWire("nvidia/personaplex-7b-v1", "model", now, "pgx-2-personaplex", ["voice_to_voice", "audio_in", "audio_out"], voiceWsUrl));
        }

        return new SparkModelsResponseWire("list", [.. list], voiceWsUrl);
    }

    /// <summary>Reads everything once, for the specs. In the gateway the background loops do it, each part at its own pace.</summary>
    public Task RefreshAsync(CancellationToken ct)
        => Task.WhenAll(ReadChatAsync(ct), ReadMuseAsync(ct), ReadVoiceAsync(ct), ReadHeadMemoryAsync(ct), ReadWorkerMemoryAsync(ct), ReadImageFilesAsync(ct), ReadDigestsAsync(ct));

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_opts.HostMode) { return Task.CompletedTask; }

        // Now, so that the first answer does not wait for the disk.
        _ = identity.Id;
        return Task.WhenAll(
            KeepAsync(ReadChatAsync, EnginesEvery, stoppingToken),
            KeepAsync(ReadMuseAsync, EnginesEvery, stoppingToken),
            KeepAsync(ReadVoiceAsync, EnginesEvery, stoppingToken),
            KeepAsync(ReadHeadMemoryAsync, EnginesEvery, stoppingToken),
            KeepAsync(ReadWorkerMemoryAsync, WorkerMemoryEvery, stoppingToken),
            KeepAsync(ReadImageFilesAsync, FilesAndImagesEvery, stoppingToken),
            KeepAsync(ReadDigestsAsync, FilesAndImagesEvery, stoppingToken));
    }

    /// <summary>One slow read holds up no other, and one that fails is tried again at its next turn.</summary>
    private async Task KeepAsync(Func<CancellationToken, Task> read, TimeSpan every, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                try
                {
                    await read(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "A part of the cluster's status could not be read. Its last value stays.");
                }

                await Task.Delay(every, _clock, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private async Task ReadChatAsync(CancellationToken ct)
    {
        var at = _clock.GetUtcNow();
        var models = cluster.ReadTextAsync(new Uri(_opts.VllmEndpoint, "/v1/models"), ct);
        var metrics = cluster.ReadTextAsync(new Uri(_opts.VllmEndpoint, "/metrics"), ct);
        var version = cluster.ReadTextAsync(new Uri(_opts.VllmEndpoint, "/version"), ct);
        await Task.WhenAll(models, metrics, version).ConfigureAwait(false);

        SparkBackendState state;
        if (models.Result is not null)
        {
            _chatAnsweredAt = at;
            state = SparkBackendState.Loaded;
        }
        else
        {
            state = await IsChatStartingAsync(ct).ConfigureAwait(false) ? SparkBackendState.Starting : SparkBackendState.Down;
        }

        _chat = new ChatReading(
            at,
            state,
            Parse(models.Result, NvidiaSparkJsonContext.Default.SparkEngineModelsWire)?.Data?.FirstOrDefault(static model => model.MaxModelLen > 0)?.MaxModelLen,
            metrics.Result is { } page
                ? NvidiaSparkClusterService.ParseEngineMetrics(page) with { Version = Parse(version.Result, NvidiaSparkJsonContext.Default.SparkEngineVersionWire)?.Version }
                : null);
    }

    /// <summary>
    /// vLLM opens its port only when the model is in memory, minutes after its container started. So a silent engine is starting
    /// when its container runs and has not answered since it started.
    /// </summary>
    private async Task<bool> IsChatStartingAsync(CancellationToken ct)
    {
        try
        {
            var look = await processes.RunAsync(
                "docker",
                ["inspect", "--format", "{{.State.Status}} {{.State.StartedAt}}", HeadEngineContainer],
                TimeSpan.FromSeconds(5),
                ct).ConfigureAwait(false);
            return look.ExitCode == 0
                && look.StdOut.Trim().Split(' ') is ["running", var started]
                && DateTimeOffset.TryParse(started, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var startedAt)
                && startedAt > _chatAnsweredAt
                && _clock.GetUtcNow() - startedAt < ChatStartLimit;
        }
        catch (Exception ex) when (NvidiaSparkClusterService.IsFailedRun(ex) && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task ReadMuseAsync(CancellationToken ct)
    {
        switch (await cluster.ProbeAsync(new Uri(_opts.LlamaEndpoint, "/health"), ct).ConfigureAwait(false))
        {
            case HttpStatusCode.OK:
                var properties = await cluster.ReadTextAsync(new Uri(_opts.LlamaEndpoint, "/props"), ct).ConfigureAwait(false);
                _muse = new SparkBackendWire(
                    SparkBackendState.Loaded,
                    Parse(properties, NvidiaSparkJsonContext.Default.SparkLlamaPropsWire)?.DefaultGenerationSettings?.NCtx);
                break;

            // llama.cpp opens its port at once and answers 503 until the model is in memory.
            case HttpStatusCode.ServiceUnavailable:
                _muse = new SparkBackendWire(SparkBackendState.Starting);
                break;
            case null:
                _muse = new SparkBackendWire(cluster.HasMuseFiles() ? SparkBackendState.OnDemand : SparkBackendState.NotConfigured);
                break;
            default:
                _muse = new SparkBackendWire(SparkBackendState.Down);
                break;
        }
    }

    private async Task ReadVoiceAsync(CancellationToken ct)
    {
        var page = new UriBuilder(_opts.PersonaPlexWsEndpoint)
        {
            Scheme = _opts.PersonaPlexWsEndpoint.Scheme is "wss" or "https" ? "https" : "http",
            Path = "/",
            Query = string.Empty,
        };
        var answer = await cluster.ProbeAsync(page.Uri, ct).ConfigureAwait(false);
        _voice = new SparkBackendWire(answer is HttpStatusCode.UpgradeRequired or (>= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices)
            ? SparkBackendState.Loaded
            : SparkBackendState.Down);
    }

    private async Task ReadImageFilesAsync(CancellationToken ct)
        => _images = new SparkBackendWire(await cluster.FindImageFilesAsync(ct).ConfigureAwait(false));

    private Task ReadHeadMemoryAsync(CancellationToken ct)
    {
        var at = _clock.GetUtcNow();
        _head = new MemoryReading(at, _headSwap.Add(memory.ReadLocal(), at));
        return Task.CompletedTask;
    }

    /// <summary>The last figures stay for as long as the worker does not answer. Their age tells.</summary>
    private async Task ReadWorkerMemoryAsync(CancellationToken ct)
    {
        try
        {
            if (await memory.ReadWorkerAsync(ct).ConfigureAwait(false) is { } read)
            {
                var at = _clock.GetUtcNow();
                _worker = new MemoryReading(at, _workerSwap.Add(read, at));
            }
        }
        catch (Exception ex) when (NvidiaSparkClusterService.IsFailedRun(ex) && !ct.IsCancellationRequested)
        {
            logger?.LogDebug(ex, "The worker node did not give its memory in time.");
        }
    }

    private async Task ReadDigestsAsync(CancellationToken ct)
    {
        var limit = TimeSpan.FromSeconds(10);
        var head = ReadDigestAsync(processes.RunAsync("/bin/sh", ["-c", InspectImage(HeadEngineContainer)], limit, ct), ct);
        var worker = string.IsNullOrWhiteSpace(_opts.WorkerSshHost)
            ? Task.FromResult<string?>(null)
            : ReadDigestAsync(cluster.RunOnWorkerAsync(InspectImage(WorkerEngineContainer), limit, ct), ct);
        _digests = new ImageDigests(await head.ConfigureAwait(false), await worker.ConfigureAwait(false));

        static string InspectImage(string container)
            => $"docker image inspect --format '{{{{join .RepoDigests \" \"}}}}' \"$(docker inspect --format '{{{{.Image}}}}' {container})\"";
    }

    private static async Task<string?> ReadDigestAsync(Task<SparkProcessResult> run, CancellationToken ct)
    {
        try
        {
            var res = await run.ConfigureAwait(false);
            const string Mark = "@sha256:";
            var at = res.StdOut.IndexOf(Mark, StringComparison.Ordinal);
            if (res.ExitCode != 0 || at < 0) { return null; }

            var hex = res.StdOut.AsSpan(at + Mark.Length);
            return hex.Length >= 64 && !hex[..64].ContainsAnyExcept("0123456789abcdef") ? $"sha256:{hex[..64]}" : null;
        }
        catch (Exception ex) when (NvidiaSparkClusterService.IsFailedRun(ex) && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static T? Parse<T>(string? json, JsonTypeInfo<T> type)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) { return null; }
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private (SparkBackendStatesWire States, SparkBackendsStatusWire CanServe) Backends(ChatReading? chat)
    {
        var (muse, voice, images) = (_muse, _voice, _images);
        var states = new SparkBackendStatesWire(
            chat?.State ?? SparkBackendState.Starting,
            muse is null || cluster.MuseIsStarting ? SparkBackendState.Starting : muse.State,
            voice?.State ?? SparkBackendState.Starting,
            images?.State ?? SparkBackendState.Starting);

        // A request for Muse starts it, or waits while it starts.
        return (states, new SparkBackendsStatusWire(
            states.DeepSeekV4Flash == SparkBackendState.Loaded,
            muse is not null && states.MuseGlimmerUncensored is SparkBackendState.Loaded or SparkBackendState.OnDemand or SparkBackendState.Starting,
            states.PersonaPlex7b == SparkBackendState.Loaded,
            states.FluxSchnell == SparkBackendState.OnDemand));
    }

    private static string StatusOf(SparkBackendStatesWire states)
        => states.DeepSeekV4Flash == SparkBackendState.Loaded ? "ok" : "degraded";

    private static string SummaryOf(SparkBackendStatesWire states)
    {
        return $"DeepSeek {Words(states.DeepSeekV4Flash)}, Muse {Words(states.MuseGlimmerUncensored)}, voice {Words(states.PersonaPlex7b)}, images {Words(states.FluxSchnell)}";

        static string Words(SparkBackendState state) => state switch
        {
            SparkBackendState.Loaded => "loaded",
            SparkBackendState.OnDemand => "on demand",
            SparkBackendState.Starting => "starting",
            SparkBackendState.NotConfigured => "not configured",
            _ => "down",
        };
    }

    private SparkEngineWire? EngineOf(ChatReading? chat)
        => chat?.Engine is { } engine ? engine with { ImageDigest = _digests.Head, WorkerImageDigest = _digests.Worker } : null;

    private static SparkNodeMemoryWire? Aged(MemoryReading? reading, DateTimeOffset now)
        => reading is null ? null : reading.Memory with { AgeSec = Seconds(now - reading.At) };

    private static double? AgeOf(ChatReading? chat, MemoryReading? head, DateTimeOffset now)
        => chat is null || head is null ? null : Seconds(now - (chat.At < head.At ? chat.At : head.At), digits: 3);

    private static double Seconds(TimeSpan age, int digits = 1) => Math.Round(Math.Max(0, age.TotalSeconds), digits);

    private string? PublicUrl(string scheme, string path)
        => string.IsNullOrWhiteSpace(_opts.PublicHost) ? null : $"{scheme}://{_opts.PublicHost.Trim()}:{_opts.PublicPort}{path}";

    /// <summary>The time is when the read began, so that what is newer than it is surely not in it.</summary>
    private sealed record ChatReading(DateTimeOffset At, SparkBackendState State, int? ContextLength, SparkEngineWire? Engine);

    private sealed record MemoryReading(DateTimeOffset At, SparkNodeMemoryWire Memory);

    private sealed record ImageDigests(string? Head, string? Worker);

    /// <summary>Turns a node's swap counters, which count since it booted, into a rate between two reads.</summary>
    private sealed class SwapRate
    {
        private SparkNodeMemoryWire? _last;
        private DateTimeOffset _lastAt;

        public SparkNodeMemoryWire Add(SparkNodeMemoryWire now, DateTimeOffset at)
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

        /// <summary>No rate from one read, and none across a reboot, where the counter starts again.</summary>
        private static double? PerSecond(double? before, double? after, double seconds)
            => after >= before ? Math.Round((after.Value - before.Value) / seconds, 2) : null;
    }
}
