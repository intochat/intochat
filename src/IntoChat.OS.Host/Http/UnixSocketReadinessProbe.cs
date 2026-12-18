// os-only: Sub-millisecond Unix Domain Socket readiness probe and URI connector helpers for Kernel <-> Shell and Sandbox IPC.
using System.Net.Sockets;

namespace IntoChat.OS.Host.Http;

public static class UnixSocketReadinessProbe
{
    public const string UnixScheme = "unix";
    public const string UnixUriPrefix = "unix://";

    public static bool TryExtractSocketPath(string? rawUriOrPath, out string socketPath)
    {
        socketPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUriOrPath))
        {
            return false;
        }

        var trimmed = rawUriOrPath.Trim();
        if (trimmed.StartsWith("http://unix:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://unix:", StringComparison.OrdinalIgnoreCase))
        {
            var colonIdx = trimmed.IndexOf("unix:", StringComparison.OrdinalIgnoreCase);
            var pathPart = trimmed[(colonIdx + "unix:".Length)..];
            if (string.IsNullOrWhiteSpace(pathPart))
            {
                return false;
            }

            if (OperatingSystem.IsWindows()
                && pathPart.Length >= 3
                && pathPart[0] == '/'
                && char.IsAsciiLetter(pathPart[1])
                && pathPart[2] == ':')
            {
                pathPart = pathPart[1..];
            }

            socketPath = Path.GetFullPath(pathPart);
            return true;
        }

        if (trimmed.StartsWith(UnixUriPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var pathPart = trimmed[UnixUriPrefix.Length..];
            if (string.IsNullOrWhiteSpace(pathPart))
            {
                return false;
            }

            // Support both unix:///run/intochat/neurons.sock and Windows unix://C:/temp/test.sock
            if (OperatingSystem.IsWindows()
                && pathPart.Length >= 3
                && pathPart[0] == '/'
                && char.IsAsciiLetter(pathPart[1])
                && pathPart[2] == ':')
            {
                pathPart = pathPart[1..];
            }

            socketPath = Path.GetFullPath(pathPart);
            return true;
        }

        if (trimmed.StartsWith("http+unix://", StringComparison.OrdinalIgnoreCase))
        {
            var encoded = trimmed["http+unix://".Length..];
            var slash = encoded.IndexOf('/', StringComparison.Ordinal);
            var rawSock = slash >= 0 ? encoded[..slash] : encoded;
            var decoded = Uri.UnescapeDataString(rawSock);
            if (!string.IsNullOrWhiteSpace(decoded))
            {
                socketPath = Path.GetFullPath(decoded);
                return true;
            }
        }

        return false;
    }

    public static string ToUnixUri(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var normalized = Path.GetFullPath(socketPath).Replace('\\', '/');
        return normalized.StartsWith('/') ? $"unix://{normalized}" : $"unix:///{normalized}";
    }

    public static SocketsHttpHandler CreateUnixSocketsHttpHandler(string socketPath)
        => DigitalBrain.Capabilities.Http.Egress.UnixSocketHandler(socketPath);

    public static HttpClient CreateUnixHttpClient(string socketPath)
        => DigitalBrain.Capabilities.Http.Egress.OwnedUnixSocketClient(socketPath);

    public static bool IsListening(string socketPath)
    {
        if (string.IsNullOrWhiteSpace(socketPath) || !File.Exists(socketPath))
        {
            return false;
        }

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(Path.GetFullPath(socketPath)));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static async ValueTask<bool> WaitUntilListeningAsync(
        string socketPath,
        TimeSpan timeout,
        CancellationToken ct = default,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var fullPath = Path.GetFullPath(socketPath);
        var clock = timeProvider ?? TimeProvider.System;
        var started = clock.GetTimestamp();
        var delayMs = 2;

        while (clock.GetElapsedTime(started) <= timeout)
        {
            ct.ThrowIfCancellationRequested();

            if (File.Exists(fullPath))
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(fullPath), ct).ConfigureAwait(false);
                    return true;
                }
                catch (SocketException)
                {
                    // Not accepting yet or stale; continue micro-backoff.
                }
            }

            if (clock.GetElapsedTime(started) >= timeout)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(delayMs), clock, ct).ConfigureAwait(false);
            delayMs = Math.Min(25, delayMs + 3);
        }

        return false;
    }
}
