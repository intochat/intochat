using System.Net;
using System.Net.Sockets;

namespace DigitalBrain.Capabilities.Http;

// The handler's connect: resolves the host, keeps only public addresses (never loopback, link-local, private, unique-local,
// unspecified or multicast, IPv4-mapped included) and connects to the first that answers. A host with none is refused before any
// socket opens, so an allowed name that resolves inward cannot reach the host's own network. Checking the address actually
// connected to, not the name, defeats DNS rebinding. allowLoopback also keeps loopback addresses, for a process that runs on
// the person's own machine and may reach a local server; never for a hosted one.
public sealed class VettedConnect(VettedConnect.Resolver resolve, bool allowLoopback = false)
{
    public delegate Task<IPAddress[]> Resolver(string host, CancellationToken ct);

    public static readonly Resolver Dns = static (host, ct) => System.Net.Dns.GetHostAddressesAsync(host, ct);

    // The one handler for a request to an address a person or a model named: no redirect followed (a hop could lead inward),
    // no proxy (the vetted address is the one connected to), and every connection vetted.
    public static SocketsHttpHandler Handler(bool allowLoopback = false, Resolver? resolve = null)
        => new() { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = new VettedConnect(resolve ?? Dns, allowLoopback).Connect };

    // For a client that opens its own connection (a websocket the SDK dials): every address the host resolves to now must be
    // allowed, so none it might pick is inward. The connection itself is not vetted, so a host that rebinds between this
    // check and the dial is not caught; a client with a connect hook uses Handler instead.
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
        var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await resolve(host, ct).ConfigureAwait(false);
        Exception? last = null;
        foreach (var address in Allowed(host, addresses, allowLoopback))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException error)
            {
                socket.Dispose();
                last = error;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new HttpRequestException($"Could not connect to {host}.", last);
    }

    // The public addresses of host, in resolver order; none is a refusal.
    public static IPAddress[] Public(string host, IReadOnlyList<IPAddress> addresses) => Allowed(host, addresses, allowLoopback: false);

    // The public addresses of host, and its loopback ones when allowLoopback, in resolver order; none is a refusal.
    public static IPAddress[] Allowed(string host, IReadOnlyList<IPAddress> addresses, bool allowLoopback)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        var vetted = addresses.Where(allowLoopback ? HttpHosts.IsPublicOrLoopback : HttpHosts.IsPublic).ToArray();
        return vetted.Length > 0 ? vetted : throw new HostNotAllowedException(host);
    }
}
