using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI.Realtime;
using RealtimeSessionOptions = Microsoft.Extensions.AI.RealtimeSessionOptions;

namespace IntoChat.OS.Modules.AI.Voice;

internal interface IInterruptibleRealtimeSession
{
    Task InterruptAndTruncateAsync(string? interruptedItemId, int playedAudioMs, CancellationToken ct);
}

internal sealed class NativeOpenAiRealtimeClient : IRealtimeClient
{
    private readonly RealtimeClient _client;
    private readonly string _modelId;
    private readonly ILogger? _logger;

    public NativeOpenAiRealtimeClient(string apiKey, string modelId, ILogger? logger = null)
        : this(new RealtimeClient(apiKey), modelId, logger)
    {
    }

    public NativeOpenAiRealtimeClient(RealtimeClient client, string modelId, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        _client = client;
        _modelId = modelId.Trim();
        _logger = logger;
    }

    public async Task<IRealtimeClientSession> CreateSessionAsync(
        RealtimeSessionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = !string.IsNullOrWhiteSpace(options?.Model) ? options.Model.Trim() : _modelId;
        var sessionClient = await _client.StartConversationSessionAsync(model, options: null, cancellationToken).ConfigureAwait(false);
        try
        {
            var session = new NativeOpenAiRealtimeSession(sessionClient, options, _logger);
            if (options is not null) { await session.ConfigureAsync(options, cancellationToken).ConfigureAwait(false); }
            return session;
        }
        catch
        {
            sessionClient.Dispose();
            throw;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null) { return null; }
        if (serviceType.IsInstanceOfType(this)) { return this; }
        return serviceType.IsInstanceOfType(_client) ? _client : null;
    }

    public void Dispose() { }
}
