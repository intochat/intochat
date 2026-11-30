using System.ClientModel.Primitives;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Log;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Models;

// The HTTP client every keyed provider talks through: chat, embeddings, images, Hear and Speak. A person may type the
// provider's endpoint (the integration's Endpoint setting), so the kernel's own request must not reach its network: the shared
// vetted handler (VettedConnect.Handler) follows no redirect (the API key rides on every request), uses no proxy, and vets every
// connection at connect time, which also defeats DNS rebinding. Loopback only when the kernel runs on the person's own machine
// (AIOptions.LoopbackReachable), for a local OpenAI-compatible server.
internal static class ProviderEndpointHttp
{
    private static readonly Lazy<SocketsHttpHandler> Hosted = new(() => VettedConnect.Handler(allowLoopback: false));
    private static readonly Lazy<SocketsHttpHandler> Local = new(() => VettedConnect.Handler(allowLoopback: true));

    // A client of its own over the shared handler, so an SDK that disposes its client never closes the pool. The SDKs apply
    // their own per-request network timeout.
    public static HttpClient Client(AIOptions configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var handler = configuration.LoopbackReachable ? Local.Value : Hosted.Value;
        return new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static HttpClientPipelineTransport Transport(AIOptions configuration) => new(Client(configuration));

    // OpenAI client options on the vetted transport, with the endpoint (when one is named) checked first.
    public static OpenAIClientOptions OpenAI(AIOptions configuration, Uri? endpoint, TimeSpan? networkTimeout = null)
    {
        var options = new OpenAIClientOptions { Transport = Transport(configuration) };
        if (networkTimeout is { } timeout) { options.NetworkTimeout = timeout; }
        if (endpoint is not null) { options.Endpoint = Require(endpoint, configuration); }
        return options;
    }

    // Refuses before any request an endpoint whose literal address the connect-time guard would refuse anyway, so the error
    // names the endpoint instead of a failed connection. Host names are judged at connect time.
    public static Uri Require(Uri endpoint, AIOptions configuration)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!HttpHosts.IsAllowedEndpoint(endpoint, requireHttps: false) || (endpoint.IsLoopback && !configuration.LoopbackReachable))
        {
            throw new ArgumentException(
                $"The provider endpoint '{(endpoint.IsAbsoluteUri ? endpoint.IdnHost : "(no host)")}' is not an address this kernel may call.",
                nameof(endpoint));
        }

        return endpoint;
    }

    // A realtime (websocket) endpoint: the SDK dials the socket itself and offers no connect hook, so besides the literal check
    // every address the host resolves to now must be allowed. A host that rebinds between this check and the dial is not caught.
    public static async Task<Uri> RequireRealtime(Uri endpoint, AIOptions configuration, VettedConnect.Resolver? resolve = null, CancellationToken ct = default)
    {
        Require(endpoint, configuration);
        try
        {
            await VettedConnect.RequireResolvesAllowed(endpoint, configuration.LoopbackReachable, resolve, ct).ConfigureAwait(false);
        }
        catch (HostNotAllowedException error)
        {
            throw new ArgumentException($"The provider endpoint '{endpoint.IdnHost}' resolves to an address this kernel may not call.", nameof(endpoint), error);
        }
        catch (System.Net.Sockets.SocketException error)
        {
            // A host that does not resolve now cannot be dialled either: the SDK's own dial fails, so nothing is refused here.
            IntoChat.OS.Host.Logging.OsConsoleLog.For(typeof(ProviderEndpointHttp)).LogSwallowed(error, $"resolving realtime endpoint '{endpoint.IdnHost}'; left to the SDK's own dial");
        }

        return endpoint;
    }
}
