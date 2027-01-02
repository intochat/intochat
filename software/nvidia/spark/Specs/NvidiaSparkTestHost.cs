using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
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
    private readonly DirectoryInfo? _ownHome;
    private int _healthRequests;

    private NvidiaSparkTestHost(WebApplication app, DirectoryInfo? ownHome, Type?[] packageSeams, FakeSparkMachine machine, FakeSparkEngines engines, FakeTimeProvider clock)
    {
        _app = app;
        _ownHome = ownHome;
        PackageSeams = packageSeams;
        Machine = machine;
        Engines = engines;
        Clock = clock;
        Client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(NvidiaSparkTestHost));
        Client.BaseAddress = new Uri(app.Urls.Single());
    }

    /// <summary>What the package registered for the four seams before the fakes took their place.</summary>
    public IReadOnlyList<Type?> PackageSeams { get; }
    public FakeSparkMachine Machine { get; }
    public FakeSparkEngines Engines { get; }
    public FakeTimeProvider Clock { get; }
    public HttpClient Client { get; }
    public IServiceProvider Services => _app.Services;

    /// <summary>
    /// Zero, as in the real gateway, when a health request reads nothing. At one, each health request reads everything first. At
    /// three, only each third one does, and the others find a status that is a second older.
    /// </summary>
    public int HealthRequestsPerRead { get; set; }

    /// <param name="background">
    /// Without it, the package's background reads do not run, and the spec says when the status is read: <see cref="ReadStatusAsync"/>.
    /// </param>
    public static async Task<NvidiaSparkTestHost> StartAsync(
        CancellationToken ct,
        Uri? voiceEngine = null,
        bool background = false,
        Dictionary<string, string?>? settings = null,
        string? home = null,
        ISparkDatagramPort? port = null,
        Action<FakeSparkMachine, FakeSparkEngines>? before = null)
    {
        var machine = new FakeSparkMachine();
        var engines = new FakeSparkEngines();
        before?.Invoke(machine, engines);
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
        builder.Configuration.AddInMemoryCollection((settings ?? []).Select(setting => KeyValuePair.Create($"{section}:{setting.Key}", setting.Value)));

        NvidiaSparkSoftware.ConfigureServices(builder.Services, builder.Configuration);
        Type?[] packageSeams = [.. builder.Services
            .Where(static service => service.ServiceType == typeof(ISparkProcessRunner)
                || service.ServiceType == typeof(ISparkNodeMemoryReader)
                || service.ServiceType == typeof(ISparkFileProbe)
                || service.ServiceType == typeof(ISparkDatagramPort))
            .Select(static service => service.ImplementationType)];
        builder.Services.Replace(ServiceDescriptor.Singleton<ISparkProcessRunner>(machine));
        builder.Services.Replace(ServiceDescriptor.Singleton<ISparkNodeMemoryReader>(machine));
        builder.Services.Replace(ServiceDescriptor.Singleton<ISparkFileProbe>(machine));
        builder.Services.Replace(ServiceDescriptor.Singleton(port ?? new LoopbackPort()));
        if (!background)
        {
            builder.Services.Remove(builder.Services.Single(static service => service.ServiceType == typeof(IHostedService)
                && service.ImplementationFactory?.GetType().GenericTypeArguments[1] == typeof(SparkStatusCache)));
        }

        var ownHome = home is null ? Directory.CreateTempSubdirectory("intochat-spark-spec-") : null;
        builder.Services.AddSingleton(new SovereignHome(SovereignPersistenceMode.PortableStateful, home ?? ownHome!.FullName, IsInMemory: false, MasterKeyCustodyKind.File));
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddHttpClient(NvidiaSparkClusterService.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => engines);
        builder.Services.AddHttpClient(nameof(NvidiaSparkTestHost))
            .ConfigurePrimaryHttpMessageHandler(() => new LoopbackEngine(engines));

        var app = builder.Build();
        NvidiaSparkTestHost? host = null;
        app.Use(async (http, next) =>
        {
            if (http.Request.Path == "/cluster/health") { await host!.BeforeHealthAsync(http.RequestAborted); }
            await next(http);
        });
        app.UseWebSockets();
        foreach (var module in app.Services.GetServices<IHttpModule>()) { module.Configure(app); }
        await app.StartAsync(ct);
        return host = new NvidiaSparkTestHost(app, ownHome, packageSeams, machine, engines, clock);
    }

    /// <summary>The folder that stands for the kernel's home. It goes away with this host.</summary>
    public string Home => _ownHome!.FullName;

    public void Write(string file, string text) => File.WriteAllText(Path.Combine(Home, file), text);

    public Task ReadStatusAsync(CancellationToken ct) => Services.GetRequiredService<SparkStatusCache>().RefreshAsync(ct);

    private async Task BeforeHealthAsync(CancellationToken ct)
    {
        if (HealthRequestsPerRead == 0) { return; }
        if (++_healthRequests % HealthRequestsPerRead == 0) { await ReadStatusAsync(ct); }
        else { Clock.Advance(TimeSpan.FromSeconds(1)); }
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
        _ownHome?.Delete(recursive: true);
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

    /// <summary>How long a program and a read of the worker take.</summary>
    public TimeSpan Delay { get; set; }

    public async Task<SparkProcessResult> RunAsync(string fileName, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        string[] list = [.. args];
        Runs.Enqueue((fileName, list));
        if (Stuck) { await Task.Delay(Timeout.Infinite, ct); }
        if (Delay > TimeSpan.Zero) { await Task.Delay(Delay, ct); }
        return OnRun(fileName, list);
    }

    public SparkNodeMemoryWire ReadLocal() => Local;

    public async Task<SparkNodeMemoryWire?> ReadWorkerAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _workerReads);
        if (Delay > TimeSpan.Zero) { await Task.Delay(Delay, ct); }
        return WorkerError is { } error ? throw error : Worker;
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
    public string ModelsReply { get; set; } = """{"object":"list","data":[{"id":"deepseek-v4-flash","max_model_len":32768}]}""";
    public string PropertiesReply { get; set; } = """{"default_generation_settings":{"n_ctx":8192}}""";

    /// <summary>llama.cpp answers, and says that its model is not in memory yet.</summary>
    public bool LlamaIsLoading { get; set; }

    /// <summary>How long every answer takes.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Given the request body, the event stream to answer a streamed chat request with.</summary>
    public Func<string, string>? OnStream { get; set; }

    /// <summary>A streamed answer never ends after its text, and any other answer never comes.</summary>
    public bool Stuck { get; set; }
    public string ChatReply { get; set; } = """{"choices":[{"message":{"content":"hello"}}],"usage":{"prompt_tokens":3,"completion_tokens":2,"total_tokens":5}}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        Requests.Enqueue(uri);
        if (Delay > TimeSpan.Zero) { await Task.Delay(Delay, cancellationToken); }
        if (!Up.ContainsKey(uri.Host)) { throw new HttpRequestException($"{uri.Host} is down."); }

        if (Stuck && OnStream is null && request.Method == HttpMethod.Post) { await Task.Delay(Timeout.Infinite, cancellationToken); }

        var status = uri.Host switch
        {
            NvidiaSparkTestHost.VoiceHost => HttpStatusCode.UpgradeRequired,
            NvidiaSparkTestHost.LlamaHost when LlamaIsLoading => HttpStatusCode.ServiceUnavailable,
            _ => HttpStatusCode.OK,
        };
        var body = uri.AbsolutePath switch
        {
            "/metrics" => MetricsPage,
            "/version" => VersionReply,
            "/v1/models" => ModelsReply,
            "/props" => PropertiesReply,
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

/// <summary>Opens a free UDP port on loopback, whatever port the gateway asks for, so a spec never listens on the port of a real gateway.</summary>
internal sealed class LoopbackPort : ISparkDatagramPort
{
    private readonly ConcurrentQueue<LoopbackSocket> _opened = new();

    public IReadOnlyCollection<LoopbackSocket> Opened => _opened;

    public ISparkDatagramSocket Open(int port)
    {
        var socket = new LoopbackSocket();
        _opened.Enqueue(socket);
        return socket;
    }
}

internal sealed class LoopbackSocket : ISparkDatagramSocket
{
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly SparkDatagramSocket _socket;
    private readonly CancellationTokenSource _broken = new();
    private int _sendsToFail;

    public LoopbackSocket() => _socket = new SparkDatagramSocket(_udp);

    public IPEndPoint Address => (IPEndPoint)_udp.Client.LocalEndPoint!;

    public void FailNextSend() => Interlocked.Increment(ref _sendsToFail);

    /// <summary>From now on the socket only gives errors, as after the network went away.</summary>
    public void Break() => _broken.Cancel();

    public async ValueTask<UdpReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, _broken.Token);
        try
        {
            return await _socket.ReceiveAsync(either.Token);
        }
        catch (OperationCanceledException) when (_broken.IsCancellationRequested)
        {
            throw new SocketException((int)SocketError.NetworkDown);
        }
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> datagram, IPEndPoint to, CancellationToken ct)
        => Interlocked.Exchange(ref _sendsToFail, 0) > 0
            ? throw new SocketException((int)SocketError.HostUnreachable)
            : _socket.SendAsync(datagram, to, ct);

    public void Dispose()
    {
        _socket.Dispose();
        _broken.Dispose();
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
