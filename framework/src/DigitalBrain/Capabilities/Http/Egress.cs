using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Capabilities.Http;

public sealed record MeshPeerOptions(
    X509Certificate2 ClientCertificate,
    Func<X509Certificate2, bool> ValidateServerCertificate,
    Uri? LoopbackSocks5ProxyUri = null,
    bool AllowLoopbackDirect = false);

public static class Egress
{
    // The one outbound handler: no redirect followed (a hop could lead inward, and a key or token may ride on every request),
    // no proxy (the vetted address is the one connected to), and every connection vetted against the policy.
    public static SocketsHttpHandler Handler(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        var connect = new VettedConnect(resolve ?? VettedConnect.Dns, policy.ReachesLoopback(host), policy.Reach == EgressReach.FixedHosts ? policy : null);
        return new() { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = connect.Connect };
    }

    // An IEgress for code that runs without the service container (a static helper, a fallback): every name gets a client over
    // one shared handler of this policy. Hold it; it owns that handler's connection pool.
    public static IEgress Standalone(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        return new StandaloneEgress(new Lazy<SocketsHttpHandler>(() => Handler(policy, host, resolve)));
    }

    // A client that owns a handler of this policy, for one long-lived holder that disposes it.
    public static HttpClient OwnedClient(EgressPolicy policy, EgressHost host, VettedConnect.Resolver? resolve = null)
        => new(Handler(policy, host, resolve), disposeHandler: true);

    /// <summary>
    /// Builds a Unix Domain Socket outbound handler (no redirects, no proxy, direct <see cref="System.Net.Sockets.UnixDomainSocketEndPoint"/>
    /// connect) for confined local IPC across network namespaces (<c>unix://</c> endpoints).
    /// </summary>
    public static SocketsHttpHandler UnixSocketHandler(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var fullPath = Path.GetFullPath(socketPath);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new System.Net.Sockets.Socket(
                    System.Net.Sockets.AddressFamily.Unix,
                    System.Net.Sockets.SocketType.Stream,
                    System.Net.Sockets.ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new System.Net.Sockets.UnixDomainSocketEndPoint(fullPath), ct).ConfigureAwait(false);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
    }

    public static HttpClient OwnedUnixSocketClient(string socketPath)
        => new(UnixSocketHandler(socketPath), disposeHandler: true);

    // The one redirect walker, since no egress handler follows a redirect: a GET to url, then each redirect it answers, at most
    // maxRedirects of them. Every address, the first included, must pass hopAllowed, or the walk throws HostNotAllowedException
    // before asking it. A redirect past the limit, or one without a location, throws HttpRequestException carrying that redirect's
    // status. read gets the first answer that is not a redirect and the address that gave it; the walker disposes every response.
    public static async Task<T> Follow<T>(HttpClient client, Uri url, Func<Uri, bool> hopAllowed, int maxRedirects, Func<Uri, HttpResponseMessage, Task<T>> read, CancellationToken ct)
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
            if (!IsRedirect(response.StatusCode))
            {
                return await read(url, response).ConfigureAwait(false);
            }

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

    // Where a redirect leads, resolved from the header's text against the address asked: on Unix a bare "/path" would otherwise
    // parse as an absolute file URI. Null when the redirect names no location.
    public static Uri? RedirectTarget(Uri asked, HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(response);
        return response.Headers.Location is { } location && Uri.TryCreate(asked, location.OriginalString, out var target) ? target : null;
    }

    // Public addresses of a hosted process: the fail-closed fallback.
    public static IEgress PublicOnly { get; } = Standalone(EgressPolicy.Public, EgressHost.Hosted);

    // Declares a named outbound client and its policy. The client is then taken from IEgress (or from IHttpClientFactory by the
    // same name); one name has one policy.
    public static IHttpClientBuilder AddEgressClient(this IServiceCollection services, string name, EgressPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return services.AddHttpClient(name).WithEgress(policy);
    }

    // Puts a client already registered under its name (a metered one) under an egress policy.
    public static IHttpClientBuilder WithEgress(this IHttpClientBuilder builder, EgressPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(policy);
        var declared = builder.Services
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<EgressDeclaration>()
            .FirstOrDefault(declaration => declaration.Name == builder.Name);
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

    // Says once where the process runs; the first registration wins.
    public static IServiceCollection AddEgressHost(this IServiceCollection services, bool loopbackReachable)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(loopbackReachable ? EgressHost.OwnMachine : EgressHost.Hosted);
        return services;
    }

    /// <summary>
    /// Builds a zero-trust Mesh peer outbound handler: no redirects, mandatory client mTLS certificate,
    /// pinned NIST P-256 server SPKI verification (zero public CA trust), and optional loopback-only SOCKS5
    /// userspace WireGuard proxy (<c>socks5://127.0.0.1:1055</c>).
    /// </summary>
    public static SocketsHttpHandler MeshPeerHandler(MeshPeerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.ClientCertificate);
        ArgumentNullException.ThrowIfNull(options.ValidateServerCertificate);
        if (!options.ClientCertificate.HasPrivateKey)
        {
            throw new ArgumentException("Mesh mTLS client certificate must carry a private key.", nameof(options));
        }

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
                ClientCertificates = [options.ClientCertificate],
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    if (certificate is null)
                    {
                        return false;
                    }

                    using var cert2 = certificate as X509Certificate2 ?? new X509Certificate2(certificate);
                    return options.ValidateServerCertificate(cert2);
                },
            },
        };

        if (options.LoopbackSocks5ProxyUri is { } proxyUri)
        {
            ValidateLoopbackSocks5Uri(proxyUri);
            handler.UseProxy = true;
            handler.Proxy = new WebProxy(proxyUri);
        }
        else
        {
            handler.UseProxy = false;
            var connect = new VettedConnect(VettedConnect.Dns, options.AllowLoopbackDirect, fixedHosts: null);
            handler.ConnectCallback = connect.Connect;
        }

        return handler;
    }

    public static IEgress StandaloneMeshPeer(MeshPeerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new StandaloneEgress(new Lazy<SocketsHttpHandler>(() => MeshPeerHandler(options)));
    }

    public static IHttpClientBuilder AddMeshEgressClient(
        this IServiceCollection services,
        string name,
        Func<IServiceProvider, MeshPeerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddSingleton(new EgressDeclaration(name, EgressPolicy.LoopbackAllowed));
        services.TryAddSingleton<IEgress, DeclaredEgress>();
        return services.AddHttpClient(name)
            .ConfigurePrimaryHttpMessageHandler(sp => MeshPeerHandler(configure(sp)));
    }

    private static void ValidateLoopbackSocks5Uri(Uri proxyUri)
    {
        if (!proxyUri.IsAbsoluteUri || !string.Equals(proxyUri.Scheme, "socks5", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Mesh userspace proxy URI must use the 'socks5' scheme: '{proxyUri}'.", nameof(proxyUri));
        }

        var host = proxyUri.IdnHost.Trim('[', ']');
        var isLoopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
        if (!isLoopback)
        {
            throw new ArgumentException($"Mesh userspace SOCKS5 proxy must bind loopback (127.0.0.1 or ::1), got '{proxyUri.Host}'.", nameof(proxyUri));
        }
    }

    private sealed class DeclaredEgress(IHttpClientFactory clients, IEnumerable<EgressDeclaration> declarations) : IEgress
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

    private sealed class StandaloneEgress(Lazy<SocketsHttpHandler> handler) : IEgress
    {
        public HttpClient Client(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return new(handler.Value, disposeHandler: false);
        }
    }
}
