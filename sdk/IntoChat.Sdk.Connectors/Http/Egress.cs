using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Sdk.Connectors.Http;

public static class Egress
{
    public static SocketsHttpHandler Handler(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        var connect = new VettedConnect(
            resolve ?? VettedConnect.Dns,
            policy.ReachesLoopback(host),
            policy.Reach == EgressReach.FixedHosts ? policy : null,
            policy.ReachesPrivateNetwork(host));
        return new() { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = connect.Connect };
    }

    public static IEgress Standalone(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        return new StandaloneEgress(new Lazy<SocketsHttpHandler>(() => Handler(policy, host, resolve)));
    }

    public static HttpClient OwnedClient(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
        => new(Handler(policy, host, resolve), disposeHandler: true);

    public static HttpClient InvokerClient(
        HttpMessageHandler handler,
        bool disposeHandler,
        Uri? baseAddress = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var client = new HttpClient(handler, disposeHandler);
        if (baseAddress is not null) { client.BaseAddress = baseAddress; }
        if (timeout is { } configuredTimeout) { client.Timeout = configuredTimeout; }
        return client;
    }

    public static SocketsHttpHandler UnixSocketHandler(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var fullPath = Path.GetFullPath(socketPath);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = (_, ct) => ConnectSocketAsync(new UnixDomainSocketEndPoint(fullPath), AddressFamily.Unix, ProtocolType.Unspecified, false, ct),
        };
    }

    public static HttpClient OwnedUnixSocketClient(string socketPath) => new(UnixSocketHandler(socketPath), disposeHandler: true);

    public static SocketsHttpHandler PinnedEndpointHandler(Func<IPEndPoint> resolveEndpoint)
    {
        ArgumentNullException.ThrowIfNull(resolveEndpoint);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = (_, ct) =>
            {
                var endpoint = resolveEndpoint();
                return ConnectSocketAsync(endpoint, endpoint.AddressFamily, ProtocolType.Tcp, true, ct);
            },
        };
    }

    internal static async ValueTask<Stream> ConnectSocketAsync(
        EndPoint endpoint, AddressFamily family, ProtocolType protocol, bool noDelay, CancellationToken ct)
    {
        var socket = new Socket(family, SocketType.Stream, protocol);
        if (noDelay) { socket.NoDelay = true; }
        try
        {
            await socket.ConnectAsync(endpoint, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public static IHttpClientBuilder AddPinnedEndpointEgressClient(
        this IServiceCollection services, string name, Func<IServiceProvider, IPEndPoint> resolveEndpoint)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(resolveEndpoint);
        services.AddSingleton(new EgressDeclaration(name, EgressPolicy.LoopbackAllowed));
        services.TryAddSingleton<IEgress, DeclaredEgress>();
        return services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(sp => PinnedEndpointHandler(() => resolveEndpoint(sp)));
    }

    public static async Task<T> Follow<T>(
        HttpClient client, Uri url, Func<Uri, bool> hopAllowed, int maxRedirects, Func<Uri, HttpResponseMessage, Task<T>> read, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(hopAllowed);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRedirects);
        var asked = url.IsAbsoluteUri ? url.Host : url.OriginalString;
        for (var hop = 0; ; hop++)
        {
            if (!hopAllowed(url))
            {
                var host = url.IsAbsoluteUri ? url.IdnHost : string.Empty;
                throw new HostNotAllowedException(host.Length == 0 ? "(no host)" : host, url.IsAbsoluteUri ? url.Scheme : null);
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!IsRedirect(response.StatusCode)) { return await read(url, response).ConfigureAwait(false); }
            if (hop >= maxRedirects)
            {
                throw new HttpRequestException(HttpRequestError.ConfigurationLimitExceeded, $"More than {maxRedirects} redirects from {asked}.", null, response.StatusCode);
            }
            url = RedirectTarget(url, response)
                ?? throw new HttpRequestException(HttpRequestError.InvalidResponse, $"A redirect from {url.Host} names no location.", null, response.StatusCode);
        }
    }

    public static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    public static Uri? RedirectTarget(Uri asked, HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(response);
        return response.Headers.Location is { } location && Uri.TryCreate(asked, location.OriginalString, out var target) ? target : null;
    }

    public static IEgress PublicOnly { get; } = Standalone(EgressPolicy.Public, EgressHost.Hosted);

    public static IHttpClientBuilder AddEgressClient(this IServiceCollection services, string name, EgressPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return services.AddHttpClient(name).WithEgress(policy);
    }

    public static IHttpClientBuilder WithEgress(this IHttpClientBuilder builder, EgressPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(policy);
        var declared = builder.Services.Select(d => d.ImplementationInstance).OfType<EgressDeclaration>().FirstOrDefault(d => d.Name == builder.Name);
        if (declared is not null)
        {
            if (declared.Policy.ToString() != policy.ToString())
            {
                throw new InvalidOperationException($"The egress client '{builder.Name}' is already declared {declared.Policy}; one name has one policy.");
            }
            return builder;
        }
        builder.Services.AddSingleton(new EgressDeclaration(builder.Name, policy));
        builder.Services.TryAddSingleton<IEgress, DeclaredEgress>();
        return builder.ConfigurePrimaryHttpMessageHandler(services => Handler(policy, services.GetService<EgressHost>() ?? EgressHost.Hosted));
    }

    public static IServiceCollection AddEgressHost(this IServiceCollection services, bool loopbackReachable)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(loopbackReachable ? EgressHost.OwnMachine : EgressHost.Hosted);
        return services;
    }

    public static SocketsHttpHandler MeshPeerHandler(MeshPeerOptions options) => MeshEgress.MeshPeerHandler(options);
    public static IEgress StandaloneMeshPeer(MeshPeerOptions options) => MeshEgress.StandaloneMeshPeer(options);
    public static IHttpClientBuilder AddMeshEgressClient(this IServiceCollection services, string name, Func<IServiceProvider, MeshPeerOptions> configure)
        => MeshEgress.AddMeshEgressClient(services, name, configure);

    internal sealed class DeclaredEgress(IHttpClientFactory clients, IEnumerable<EgressDeclaration> declarations) : IEgress
    {
        private readonly HashSet<string> _names = declarations.Select(declaration => declaration.Name).ToHashSet(StringComparer.Ordinal);

        public HttpClient Client(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return _names.Contains(name)
                ? clients.CreateClient(name)
                : throw new InvalidOperationException($"No egress client '{name}' is declared; declare it with AddEgressClient and an EgressPolicy.");
        }
    }

    internal sealed class StandaloneEgress(Lazy<SocketsHttpHandler> handler) : IEgress
    {
        public HttpClient Client(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return new(handler.Value, disposeHandler: false);
        }
    }
}
