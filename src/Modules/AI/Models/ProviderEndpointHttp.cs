using System.ClientModel.Primitives;
using DigitalBrain.Capabilities.Http;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Models;

internal static class ProviderEndpointHttp
{
    public const string HttpClientName = "IntoChat.OS.Modules.AI.Provider";

    private static readonly IEgress Hosted = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.Hosted);
    private static IEgress? _ownMachine;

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

    public static OpenAIClientOptions OpenAI(AIOptions configuration, Uri? endpoint, TimeSpan? networkTimeout = null)
    {
        var options = new OpenAIClientOptions { Transport = Transport(configuration) };
        if (networkTimeout is { } timeout) { options.NetworkTimeout = timeout; }
        if (endpoint is not null) { options.Endpoint = Require(endpoint, configuration); }
        return options;
    }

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

    public static async Task<Uri> RequireRealtime(
        Uri endpoint,
        AIOptions configuration,
        VettedConnect.Resolver? resolve = null,
        CancellationToken ct = default)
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
            throw new ArgumentException($"The provider endpoint '{endpoint.IdnHost}' could not be resolved.", nameof(endpoint), error);
        }

        return endpoint;
    }
}
