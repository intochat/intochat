using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Nvidia.Software.Spark.Internal;

namespace Nvidia.Software.Spark.Specs;

/// <summary>
/// Serves the package's real routes on a loopback port, with a fake in every place where the package would touch the
/// machine or an engine. The engine and worker names end in .invalid, which never resolves, so a call that slips past
/// a fake reaches nothing.
/// </summary>
internal sealed class NvidiaSparkTestHost : IAsyncDisposable
{
    public const string VllmHost = "vllm.invalid";
    public const string LlamaHost = "llama.invalid";
    public const string VoiceHost = "voice.invalid";
    public const string WorkerHost = "worker.invalid";

    private readonly WebApplication _app;

    private NvidiaSparkTestHost(WebApplication app, Type?[] packageSeams, FakeSparkMachine machine, FakeSparkEngines engines, FakeTimeProvider clock)
    {
        _app = app;
        PackageSeams = packageSeams;
        Machine = machine;
        Engines = engines;
        Clock = clock;
        Client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(NvidiaSparkTestHost));
        Client.BaseAddress = new Uri(app.Urls.Single());
    }

    /// <summary>What the package registered for the three seams before the fakes took their place.</summary>
    public IReadOnlyList<Type?> PackageSeams { get; }
    public FakeSparkMachine Machine { get; }
    public FakeSparkEngines Engines { get; }
    public FakeTimeProvider Clock { get; }
    public HttpClient Client { get; }
    public IServiceProvider Services => _app.Services;

    public static async Task<NvidiaSparkTestHost> StartAsync(CancellationToken ct, Uri? voiceEngine = null)
    {
        var machine = new FakeSparkMachine();
        var engines = new FakeSparkEngines();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(static kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRoutingCore();

        var section = SoftwareConfiguration.Section(NvidiaSparkSoftware.PackageId);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{section}:HostMode"] = "true",
            [$"{section}:EnableLanDiscovery"] = "false",
            [$"{section}:VllmEndpoint"] = $"http://{VllmHost}",
            [$"{section}:LlamaEndpoint"] = $"http://{LlamaHost}",
            [$"{section}:PersonaPlexWsEndpoint"] = (voiceEngine ?? new Uri($"ws://{VoiceHost}")).ToString(),
            [$"{section}:WorkerSshHost"] = WorkerHost,
            [$"{section}:WorkerSshUser"] = "tester",
            [$"{section}:PublicHost"] = "gateway.invalid",
            [$"{section}:SdCliPath"] = "/fake/sd-cli",
            [$"{section}:FluxModelDir"] = "/fake/flux",
            [$"{section}:ComposeDir"] = "/fake/compose",
        });

        NvidiaSparkSoftware.ConfigureServices(builder.Services, builder.Configuration);
        Type?[] packageSeams = [.. builder.Services
            .Where(static service => service.ServiceType == typeof(ISparkProcessRunner)
                || service.ServiceType == typeof(ISparkNodeMemoryReader)
                || service.ServiceType == typeof(ISparkFileProbe))
            .Select(static service => service.ImplementationType)];
        builder.Services.Replace(ServiceDescriptor.Singleton<ISparkProcessRunner>(machine));
        builder.Services.Replace(ServiceDescriptor.Singleton<ISparkNodeMemoryReader>(machine));
        builder.Services.Replace(ServiceDescriptor.Singleton<ISparkFileProbe>(machine));
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddHttpClient(NvidiaSparkClusterService.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => engines);
        builder.Services.AddHttpClient(nameof(NvidiaSparkTestHost))
            .ConfigurePrimaryHttpMessageHandler(() => new LoopbackEngine(engines));

        var app = builder.Build();
        app.UseWebSockets();
        foreach (var module in app.Services.GetServices<IHttpModule>()) { module.Configure(app); }
        await app.StartAsync(ct);
        return new NvidiaSparkTestHost(app, packageSeams, machine, engines, clock);
    }

    public async Task<ClientWebSocket> ConnectVoiceAsync(CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new UriBuilder(Client.BaseAddress!) { Scheme = "ws", Path = "/v1/voice/ws" }.Uri, ct);
        return socket;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
        Engines.Dispose();
    }
}

internal sealed class FakeSparkMachine : ISparkProcessRunner, ISparkNodeMemoryReader, ISparkFileProbe
{
    private int _workerReads;

    public SparkNodeMemoryWire Local { get; set; } = new(128, 100, 28, 1.5);
    public SparkNodeMemoryWire? Worker { get; set; } = new(120, 40, 80, 0.25);
    public Exception? WorkerError { get; set; }
    public int WorkerReads => Volatile.Read(ref _workerReads);
    public ConcurrentDictionary<string, bool> Files { get; } = new(StringComparer.Ordinal);
    public ConcurrentQueue<(string FileName, string[] Args)> Runs { get; } = new();
    public Func<string, string[], SparkProcessResult> OnRun { get; set; } = static (_, _) => new SparkProcessResult(0, string.Empty, string.Empty);

    /// <summary>A program that is started runs until its caller gives up.</summary>
    public bool Stuck { get; set; }

    public async Task<SparkProcessResult> RunAsync(string fileName, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        string[] list = [.. args];
        Runs.Enqueue((fileName, list));
        if (Stuck) { await Task.Delay(Timeout.Infinite, ct); }
        return OnRun(fileName, list);
    }

    public SparkNodeMemoryWire ReadLocal() => Local;

    public Task<SparkNodeMemoryWire?> ReadWorkerAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _workerReads);
        return WorkerError is { } error ? Task.FromException<SparkNodeMemoryWire?>(error) : Task.FromResult(Worker);
    }

    public bool Exists(string path) => Files.ContainsKey(path);
}

/// <summary>Stands behind the package's named HTTP client. An engine that is not in <see cref="Up"/> refuses the connection.</summary>
internal sealed class FakeSparkEngines : HttpMessageHandler
{
    public ConcurrentDictionary<string, bool> Up { get; } = new(StringComparer.Ordinal)
    {
        [NvidiaSparkTestHost.VllmHost] = true,
        [NvidiaSparkTestHost.LlamaHost] = true,
        [NvidiaSparkTestHost.VoiceHost] = true,
    };

    public ConcurrentQueue<Uri> Requests { get; } = new();
    public string MetricsPage { get; set; } = string.Empty;
    public string VersionReply { get; set; } = """{"version":"0.0.0"}""";

    /// <summary>Given the request body, the event stream to answer a streamed chat request with.</summary>
    public Func<string, string>? OnStream { get; set; }

    /// <summary>A streamed answer never ends after its text, and any other answer never comes.</summary>
    public bool Stuck { get; set; }
    public string ChatReply { get; set; } = """{"choices":[{"message":{"content":"hello"}}],"usage":{"prompt_tokens":3,"completion_tokens":2,"total_tokens":5}}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        Requests.Enqueue(uri);
        if (!Up.ContainsKey(uri.Host)) { throw new HttpRequestException($"{uri.Host} is down."); }

        if (Stuck && OnStream is null && request.Method == HttpMethod.Post) { await Task.Delay(Timeout.Infinite, cancellationToken); }

        var status = uri.Host == NvidiaSparkTestHost.VoiceHost ? HttpStatusCode.UpgradeRequired : HttpStatusCode.OK;
        var body = uri.AbsolutePath switch
        {
            "/metrics" => MetricsPage,
            "/version" => VersionReply,
            _ when request.Method != HttpMethod.Post => string.Empty,
            _ when OnStream is { } stream => stream(await request.Content!.ReadAsStringAsync(cancellationToken)),
            _ => ChatReply,
        };
        return new HttpResponseMessage(status)
        {
            Content = Stuck && request.Method == HttpMethod.Post
                ? new StreamContent(new StuckStream(Encoding.UTF8.GetBytes(body)))
                : new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class StuckStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length) { await Task.Delay(Timeout.Infinite, cancellationToken); }
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}

/// <summary>Gives a spec the chat engine at a loopback address of its own, past the gateway. Every other address is real.</summary>
internal sealed class LoopbackEngine(FakeSparkEngines engines) : DelegatingHandler(new SocketsHttpHandler())
{
    private readonly HttpMessageInvoker _engine = new(engines, disposeHandler: false);

    public static Uri Address { get; } = new("http://127.0.0.1:1");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Port != Address.Port) { return base.SendAsync(request, cancellationToken); }

        request.RequestUri = new Uri($"http://{NvidiaSparkTestHost.VllmHost}{request.RequestUri.AbsolutePath}");
        return _engine.SendAsync(request, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _engine.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>A PersonaPlex stand-in on a loopback port: it says ready, then speaks the text a test gives it.</summary>
internal sealed class FakeVoiceEngine : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, WebSocket> _sessions = new(StringComparer.Ordinal);

    private FakeVoiceEngine(WebApplication app) => _app = app;

    public Uri Endpoint => new UriBuilder(_app.Urls.Single()) { Scheme = "ws" }.Uri;

    public static async Task<FakeVoiceEngine> StartAsync(CancellationToken ct)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(static kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var engine = new FakeVoiceEngine(app);
        app.UseWebSockets();
        app.Run(async http =>
        {
            using var socket = await http.WebSockets.AcceptWebSocketAsync();
            engine._sessions[engine._sessions.Count.ToString(CultureInfo.InvariantCulture)] = socket;
            try
            {
                await socket.SendAsync(new byte[] { 0x00 }, WebSocketMessageType.Binary, true, http.RequestAborted);
                var buffer = new byte[4096];
                while ((await socket.ReceiveAsync(buffer, http.RequestAborted)).MessageType != WebSocketMessageType.Close) { }
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, http.RequestAborted);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
            }
        });
        await app.StartAsync(ct);
        return engine;
    }

    public Task SayAsync(int session, string text, CancellationToken ct)
        => _sessions[session.ToString(CultureInfo.InvariantCulture)]
            .SendAsync(new byte[] { 0x02 }.Concat(Encoding.UTF8.GetBytes(text)).ToArray(), WebSocketMessageType.Binary, true, ct);

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
