using System.ClientModel.Primitives;
using IntoChat.Capabilities.Http;
using OpenAI;

namespace IntoChat.Modules.AI.Models;

internal static class ProviderEndpointHttp
{
    public const string HttpClientName = "IntoChat.Modules.AI.Provider";

    private static readonly IEgress Hosted = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.Hosted);
    private static IEgress? _ownMachine;

    public static HttpClient Client(EgressHost host)
    {
        var egress = host.LoopbackReachable
            ? LazyInitializer.EnsureInitialized(ref _ownMachine, () => Egress.Standalone(EgressPolicy.LoopbackAllowed, host))
            : Hosted;
        var client = egress.Client(HttpClientName);
        client.Timeout = Timeout.InfiniteTimeSpan;
        return client;
    }

    public static HttpClientPipelineTransport Transport(EgressHost host) => new(Client(host));

    public static OpenAIClientOptions OpenAI(EgressHost host, Uri? endpoint, TimeSpan? networkTimeout = null)
    {
        var options = new OpenAIClientOptions { Transport = Transport(host) };
        if (networkTimeout is { } timeout) { options.NetworkTimeout = timeout; }
        if (endpoint is not null) { options.Endpoint = Require(endpoint, host); }
        return options;
    }

    public static Uri Require(Uri endpoint, EgressHost host)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!HttpHosts.IsAllowedEndpoint(endpoint, requireHttps: false) || (endpoint.IsLoopback && !host.LoopbackReachable))
        {
            throw new ArgumentException(
                $"The provider endpoint '{(endpoint.IsAbsoluteUri ? endpoint.IdnHost : "(no host)")}' is not an address this kernel may call.",
                nameof(endpoint));
        }

        return endpoint;
    }

    public static async Task<Uri> RequireRealtime(
        Uri endpoint,
        EgressHost host,
        VettedConnect.Resolver? resolve = null,
        CancellationToken ct = default)
    {
        Require(endpoint, host);
        try
        {
            await VettedConnect.RequireResolvesAllowed(endpoint, host.LoopbackReachable, resolve, ct).ConfigureAwait(false);
        }
        catch (HostNotAllowedException error)
        {
            throw new ArgumentException($"The provider endpoint '{endpoint.IdnHost}' resolves to an address this kernel may not call.", nameof(endpoint), error);
        }
        catch (System.Net.Sockets.SocketException error)
        {
            throw new ArgumentException($"The provider endpoint '{endpoint.IdnHost}' could not be resolved.", nameof(endpoint), error);
        }

        return endpoint;
    }
}
