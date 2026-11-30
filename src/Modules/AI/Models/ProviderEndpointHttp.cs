using System.ClientModel.Primitives;
using DigitalBrain.Capabilities.Http;

namespace IntoChat.OS.Modules.AI.Models;

// The HTTP client every keyed provider talks through. A person may type the provider's endpoint (the integration's Endpoint
// setting), so the kernel's own request must not reach its network: no redirect followed (the API key rides on every request),
// no proxy, and every connection vetted at connect time (VettedConnect), which also defeats DNS rebinding. Loopback only when
// the kernel runs on the person's own machine (AIOptions.LoopbackReachable), for a local OpenAI-compatible server.
internal static class ProviderEndpointHttp
{
    private static readonly Lazy<SocketsHttpHandler> Hosted = new(() => Handler(allowLoopback: false));
    private static readonly Lazy<SocketsHttpHandler> Local = new(() => Handler(allowLoopback: true));

    // A client of its own over the shared handler, so an SDK that disposes its client never closes the pool. The SDKs apply
    // their own per-request network timeout.
    public static HttpClient Client(AIOptions configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var handler = configuration.LoopbackReachable ? Local.Value : Hosted.Value;
        return new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static HttpClientPipelineTransport Transport(AIOptions configuration) => new(Client(configuration));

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

    internal static SocketsHttpHandler Handler(bool allowLoopback, VettedConnect.Resolver? resolve = null)
        => new() { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = new VettedConnect(resolve ?? VettedConnect.Dns, allowLoopback).Connect };
}
