using System.Net;
using System.Net.Sockets;

namespace IntoChat.Sdk.Connectors.Http;

public sealed class VettedConnect(VettedConnect.Resolver resolve, bool allowLoopback = false, EgressPolicy? fixedHosts = null, bool allowPrivate = false)
{
    public delegate Task<IPAddress[]> Resolver(string host, CancellationToken ct);

    public static readonly Resolver Dns = static (host, ct) => System.Net.Dns.GetHostAddressesAsync(host, ct);

    public static async Task RequireResolvesAllowed(Uri url, bool allowLoopback, Resolver? resolve = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        var host = url.IdnHost.Trim('[', ']');
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await (resolve ?? Dns)(host, ct).ConfigureAwait(false);
        if (addresses.Length == 0 || Allowed(host, addresses, allowLoopback).Length != addresses.Length)
        {
            throw new HostNotAllowedException(host, url.Scheme);
        }
    }

    public async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var host = context.DnsEndPoint.Host;
        if (fixedHosts is not null && !fixedHosts.Lists(host)) { throw new HostNotAllowedException(host); }
        var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await resolve(host, ct).ConfigureAwait(false);
        Exception? last = null;
        foreach (var address in Allowed(host, addresses, allowLoopback, allowPrivate))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct).ConfigureAwait(false); return new NetworkStream(socket, ownsSocket: true); }
            catch (SocketException error) { socket.Dispose(); last = error; }
            catch { socket.Dispose(); throw; }
        }
        throw new HttpRequestException($"Could not connect to {host}.", last);
    }

    public static IPAddress[] Public(string host, IReadOnlyList<IPAddress> addresses) => Allowed(host, addresses, allowLoopback: false);

    public static IPAddress[] Allowed(string host, IReadOnlyList<IPAddress> addresses, bool allowLoopback, bool allowPrivate = false)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        var predicate = allowPrivate
            ? (Func<IPAddress, bool>)HttpHosts.IsPublicOrPrivate
            : allowLoopback
                ? HttpHosts.IsPublicOrLoopback
                : HttpHosts.IsPublic;
        var vetted = addresses.Where(predicate).ToArray();
        return vetted.Length > 0 ? vetted : throw new HostNotAllowedException(host);
    }
}
