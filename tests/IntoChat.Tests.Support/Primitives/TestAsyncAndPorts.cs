using System.Net;
using System.Net.Sockets;

namespace IntoChat.Testing
{
    public sealed class TempDirectory : IDisposable
    {
        public TempDirectory(string prefix = "intochat-test-")
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public static void DeleteIfPresent(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) { return; }
            try
            {
                if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _ = ex;
            }
        }

        public void Dispose() => DeleteIfPresent(Path);
    }

    public static class AsyncWait
    {
        public static async Task UntilCancelledAsync(CancellationToken ct)
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
            catch (OperationCanceledException) { }
        }

        public static async Task EventuallyAsync(
            Func<Task<bool>> predicate,
            TimeSpan? timeout = null,
            TimeSpan? pollInterval = null,
            Func<Task>? beforeCheck = null,
            string? message = null,
            string? description = null,
            CancellationToken ct = default)
        {
            _ = await ForValueAsync(predicate, static ok => ok, timeout, beforeCheck, message, description, ct, pollInterval);
        }

        public static async Task EventuallyAsync(
            Func<bool> predicate,
            TimeSpan? timeout = null,
            TimeSpan? pollInterval = null,
            Func<Task>? beforeCheck = null,
            string? message = null,
            string? description = null,
            CancellationToken ct = default)
        {
            _ = await ForValueAsync(() => Task.FromResult(predicate()), static ok => ok, timeout, beforeCheck, message, description, ct, pollInterval);
        }

        public static async Task<T> ForValueAsync<T>(
            Func<Task<T>> probe,
            Func<T, bool> predicate,
            TimeSpan? timeout = null,
            Func<Task>? beforeCheck = null,
            string? message = null,
            string? description = null,
            CancellationToken ct = default,
            TimeSpan? pollInterval = null)
        {
            ArgumentNullException.ThrowIfNull(probe);
            ArgumentNullException.ThrowIfNull(predicate);
            var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(10);
            var delay = pollInterval ?? TimeSpan.FromMilliseconds(25);
            if (delay < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(pollInterval), pollInterval, "Poll interval must be non-negative.");
            }

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (beforeCheck is not null) { await beforeCheck(); }
                var last = await probe();
                if (predicate(last)) { return last; }
                if (System.Diagnostics.Stopwatch.GetElapsedTime(started) >= effectiveTimeout)
                {
                    throw new TimeoutException(FormatTimeoutMessage(effectiveTimeout, message, description));
                }
                await Task.Delay(delay, ct);
            }
        }

        private static string FormatTimeoutMessage(TimeSpan timeout, string? message, string? description)
        {
            var baseText = $"Condition was not met within {timeout.TotalSeconds:F1}s.";
            var hasMessage = !string.IsNullOrWhiteSpace(message);
            var hasDescription = !string.IsNullOrWhiteSpace(description);
            if (hasMessage && hasDescription)
            {
                return $"{message} ({description}) — {baseText}";
            }

            if (hasMessage)
            {
                return $"{message} — {baseText}";
            }

            if (hasDescription)
            {
                return $"{description} — {baseText}";
            }

            return baseText;
        }

        public static async Task<T> UntilAsync<T>(
            Func<Task<T>> probe,
            Func<T, bool> predicate,
            TimeSpan? timeout = null,
            TimeSpan? pollInterval = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(probe);
            ArgumentNullException.ThrowIfNull(predicate);
            var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
            var delay = pollInterval ?? TimeSpan.FromMilliseconds(25);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var last = await probe();
                if (predicate(last)) { return last; }
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new TimeoutException($"Condition was not met within {(timeout ?? TimeSpan.FromSeconds(10)).TotalSeconds:F1}s.");
                }
                await Task.Delay(delay, ct);
            }
        }
    }
}

namespace IntoChat.Testing.Orleans
{
    public static class TopologyContext
    {
        public const string SiloPortKey = "Orleans:SiloPort";
        public const string GatewayPortKey = "Orleans:GatewayPort";
    }

    public static class PortReservation
    {
        public static PortLease ReservePair() => PortLease.Reserve(3);

        public static int ReserveLoopbackPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    public sealed class PortLease : IDisposable
    {
        private readonly TcpListener[] _listeners;

        private PortLease(TcpListener[] listeners, int[] ports)
        {
            _listeners = listeners;
            Ports = ports;
        }

        public IReadOnlyList<int> Ports { get; }
        public int HttpPort => Ports[0];
        public int SiloPort => Ports.Count > 1 ? Ports[1] : Ports[0];
        public int GatewayPort => Ports.Count > 2 ? Ports[2] : Ports[0];

        public static PortLease Reserve(int count = 3)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
            var listeners = new TcpListener[count];
            var ports = new int[count];
            for (var i = 0; i < count; i++)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                listeners[i] = listener;
                ports[i] = ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            return new PortLease(listeners, ports);
        }

        public void ReleaseForBind()
        {
            foreach (var listener in _listeners)
            {
                try { listener.Stop(); } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { _ = ex; }
            }
        }

        public void Dispose() => ReleaseForBind();
    }
}
