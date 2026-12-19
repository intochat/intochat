using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DigitalBrain.Capabilities.Http.Tests.Unit;

internal sealed class EgressRedirectServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;
    private readonly string _location;
    private int _requests;

    private EgressRedirectServer(TcpListener listener, string location)
    {
        _listener = listener;
        _location = location;
        _serving = Task.Run(ServeAsync);
    }

    public Uri Url => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/start");

    public int Requests => Volatile.Read(ref _requests);

    public static VettedConnect.Resolver Resolving(string address)
    {
        var resolved = IPAddress.Parse(address);
        return (_, _) => Task.FromResult(new[] { resolved });
    }

    public static bool IsRefusal(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException!)
        {
            if (current is HostNotAllowedException) { return true; }
        }
        return false;
    }

    public static Task<EgressRedirectServer> StartAsync(string location, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return Task.FromResult(new EgressRedirectServer(listener, location));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try { await _serving; }
        catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException) { _ = error; }
        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            using var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
            await using var stream = connection.GetStream();
            await DrainHeadersAsync(stream);
            Interlocked.Increment(ref _requests);
            var reply = $"HTTP/1.1 302 Found\r\nLocation: {_location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), _stop.Token);
        }
    }

    private async Task DrainHeadersAsync(NetworkStream stream)
    {
        var buffer = new byte[4096];
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(read), _stop.Token);
            if (count == 0) { break; }
            read += count;
            if (Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n", StringComparison.Ordinal)) { break; }
        }
    }
}
