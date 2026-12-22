using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Capabilities.Http;

public sealed record MeshPeerOptions(
    X509Certificate2 ClientCertificate,
    Func<X509Certificate2, bool> ValidateServerCertificate,
    Uri? LoopbackSocks5ProxyUri = null,
    bool AllowLoopbackDirect = false,
    bool AllowWireGuardUlaAndPrivateLan = true,
    bool Tls13Only = true);

internal static class MeshEgress
{
    public static SocketsHttpHandler MeshPeerHandler(MeshPeerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.ClientCertificate);
        ArgumentNullException.ThrowIfNull(options.ValidateServerCertificate);
        if (!options.ClientCertificate.HasPrivateKey)
        {
            throw new ArgumentException("Mesh mTLS client certificate must carry a private key.", nameof(options));
        }
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, SslOptions = CreateSslOptions(options) };
        ConfigureMeshTransport(handler, options);
        return handler;
    }

    private static SslClientAuthenticationOptions CreateSslOptions(MeshPeerOptions options)
        => new()
        {
            EnabledSslProtocols = options.Tls13Only ? SslProtocols.Tls13 : (SslProtocols.Tls13 | SslProtocols.Tls12),
            ClientCertificates = [options.ClientCertificate],
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            {
                if (certificate is null) { return false; }
                using var cert2 = certificate as X509Certificate2 ?? new X509Certificate2(certificate);
                return options.ValidateServerCertificate(cert2);
            },
        };

    private static void ConfigureMeshTransport(SocketsHttpHandler handler, MeshPeerOptions options)
    {
        if (options.LoopbackSocks5ProxyUri is { } proxyUri)
        {
            ValidateLoopbackSocks5Uri(proxyUri);
            handler.UseProxy = true;
            handler.Proxy = new WebProxy(proxyUri);
            return;
        }
        handler.UseProxy = false;
        handler.ConnectCallback = (context, ct) => ConnectMeshPeerAsync(context, options, ct);
    }

    private static async ValueTask<Stream> ConnectMeshPeerAsync(
        SocketsHttpConnectionContext context, MeshPeerOptions options, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host.Trim('[', ']');
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await VettedConnect.Dns(host, ct).ConfigureAwait(false);
        var vetted = addresses.Where(ip => IsAllowedMeshAddress(ip, options.AllowLoopbackDirect, options.AllowWireGuardUlaAndPrivateLan)).ToArray();
        if (vetted.Length == 0) { throw new HostNotAllowedException(host); }
        Exception? last = null;
        foreach (var address in vetted)
        {
            try { return await Egress.ConnectSocketAsync(new IPEndPoint(address, context.DnsEndPoint.Port), address.AddressFamily, ProtocolType.Tcp, true, ct).ConfigureAwait(false); }
            catch (SocketException err) { last = err; }
        }
        throw new HttpRequestException($"Could not connect to Mesh peer {host}.", last);
    }

    private static bool IsAllowedMeshAddress(IPAddress ip, bool allowLoopback, bool allowWireGuardUlaAndLan)
    {
        if (ip.IsIPv4MappedToIPv6) { ip = ip.MapToIPv4(); }
        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast) || ip.IsIPv6Multicast) { return false; }
        if (IPAddress.IsLoopback(ip)) { return allowLoopback; }
        if (HttpHosts.IsPublic(ip)) { return true; }
        if (!allowWireGuardUlaAndLan) { return false; }
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return !(bytes[0] == 169 && bytes[1] == 254);
        }
        return !ip.IsIPv6LinkLocal && (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;
    }

    public static IEgress StandaloneMeshPeer(MeshPeerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new Egress.StandaloneEgress(new Lazy<SocketsHttpHandler>(() => MeshPeerHandler(options)));
    }

    public static IHttpClientBuilder AddMeshEgressClient(
        this IServiceCollection services, string name, Func<IServiceProvider, MeshPeerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddSingleton(new EgressDeclaration(name, EgressPolicy.LoopbackAllowed));
        services.TryAddSingleton<IEgress, Egress.DeclaredEgress>();
        return services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(sp => MeshPeerHandler(configure(sp)));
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
}
