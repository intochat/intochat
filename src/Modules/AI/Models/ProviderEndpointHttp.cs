using System.ClientModel.Primitives;
using DigitalBrain.Capabilities.Http;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Models;

// The HTTP client every keyed provider talks through: chat, embeddings, images, Hear and Speak. A person may type the
// provider's endpoint (the integration's Endpoint setting), so the kernel's own request must not reach its network: the client is
// a loopback-allowed egress client, which follows no redirect (the API key rides on every request), uses no proxy, and vets every
// connection at connect time, which also defeats DNS rebinding. Loopback only when the kernel runs on the person's own machine
// (AIOptions.EgressHost, from the bind policy only), for a local OpenAI-compatible server. The provider factories are built
// without the service container, so the egress of each host is held here.
internal static class ProviderEndpointHttp
{
    public const string HttpClientName = "IntoChat.OS.Modules.AI.Provider";

    private static readonly IEgress Hosted = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.Hosted);
    private static IEgress? _ownMachine;

    // A client of its own over the shared handler, so an SDK that disposes its client never closes the pool. The SDKs apply
    // their own per-request network timeout.
    public static HttpClient Client(AIOptions configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var host = configuration.EgressHost;
        var egress = host.LoopbackReachable
            ? LazyInitializer.EnsureInitialized(ref _ownMachine, () => Egress.Standalone(EgressPolicy.LoopbackAllowed, host))
            : Hosted;
        var client = egress.Client(HttpClientName);
        client.Timeout = Timeout.InfiniteTimeSpan;
        return client;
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
    // every address the host resolves to now must be allowed; a host that does not resolve is refused. A host that rebinds between
    // this check and the SDK's dial is not caught (recorded in OWED.md).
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
            // Fail closed: a host that cannot be resolved now is not handed to the SDK, which would resolve it again unchecked.
            throw new ArgumentException($"The provider endpoint '{endpoint.IdnHost}' could not be resolved.", nameof(endpoint), error);
        }

        return endpoint;
    }
}
