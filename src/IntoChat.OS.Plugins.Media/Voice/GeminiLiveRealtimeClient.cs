using System.Net.WebSockets;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed class GeminiLiveRealtimeClient : IRealtimeClient
{
    internal static readonly Uri DefaultEndpoint =
        new("wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent");

    internal static readonly IEgress LiveEgress = Egress.Standalone(EgressPolicy.FixedHosts(DefaultEndpoint.IdnHost), EgressHost.Hosted);

    internal const int InputSampleRate = 16_000;
    internal const int OutputSampleRate = 24_000;

    private readonly string _modelId;
    private readonly string _apiKey;
    private readonly Uri _endpoint;
    private readonly Func<Uri, IReadOnlyDictionary<string, string>, CancellationToken, Task<WebSocket>> _socketFactory;
    private readonly ILogger? _logger;

    public GeminiLiveRealtimeClient(
        string modelId,
        string apiKey,
        Func<Uri, IReadOnlyDictionary<string, string>, CancellationToken, Task<WebSocket>>? socketFactory = null,
        Uri? endpoint = null,
        ILogger<GeminiLiveRealtimeSession>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        _modelId = modelId.Trim();
        _apiKey = apiKey.Trim();
        _endpoint = endpoint ?? DefaultEndpoint;
        _socketFactory = socketFactory ?? DefaultConnectAsync;
        _logger = logger;
    }

    public async Task<IRealtimeClientSession> CreateSessionAsync(
        RealtimeSessionOptions? sessionOptions = null,
        CancellationToken cancellationToken = default)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["x-goog-api-key"] = _apiKey };
        var socket = await _socketFactory(_endpoint, headers, cancellationToken).ConfigureAwait(false);
        try
        {
            var session = new GeminiLiveRealtimeSession(socket, _modelId, sessionOptions, _logger);
            await session.SendSetupAsync(cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    private static Task<WebSocket> DefaultConnectAsync(
        Uri endpoint, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
        => ConnectAsync(LiveEgress, endpoint, headers, ct);

    internal static async Task<WebSocket> ConnectAsync(
        IEgress egress, Uri endpoint, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        using var invoker = egress.Client(nameof(GeminiLiveRealtimeClient));
        invoker.Timeout = Timeout.InfiniteTimeSpan;
        var ws = new ClientWebSocket();
        foreach (var (name, value) in headers) { ws.Options.SetRequestHeader(name, value); }

        try
        {
            await ws.ConnectAsync(endpoint, invoker, ct).ConfigureAwait(false);
            return ws;
        }
        catch
        {
            ws.Dispose();
            throw;
        }
    }
}
