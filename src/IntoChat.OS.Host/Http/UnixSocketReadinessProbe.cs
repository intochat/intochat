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
        var rawPath = ExtractRawSocketPath(trimmed);
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        socketPath = Path.GetFullPath(NormalizeWindowsDrivePath(rawPath));
        return true;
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
        for (var delayMs = 2; clock.GetElapsedTime(started) <= timeout; delayMs = Math.Min(25, delayMs + 3))
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(fullPath) && await TryConnectAsync(fullPath, ct).ConfigureAwait(false)) { return true; }
            if (clock.GetElapsedTime(started) >= timeout) { break; }
            await Task.Delay(TimeSpan.FromMilliseconds(delayMs), clock, ct).ConfigureAwait(false);
        }
        return false;
    }

    private static string? ExtractRawSocketPath(string trimmed)
    {
        if (trimmed.StartsWith("http://unix:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://unix:", StringComparison.OrdinalIgnoreCase))
        {
            var colonIdx = trimmed.IndexOf("unix:", StringComparison.OrdinalIgnoreCase);
            return trimmed[(colonIdx + "unix:".Length)..];
        }

        if (trimmed.StartsWith(UnixUriPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[UnixUriPrefix.Length..];
        }

        if (trimmed.StartsWith("http+unix://", StringComparison.OrdinalIgnoreCase))
        {
            var encoded = trimmed["http+unix://".Length..];
            var slash = encoded.IndexOf('/', StringComparison.Ordinal);
            return Uri.UnescapeDataString(slash >= 0 ? encoded[..slash] : encoded);
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme == UnixScheme
            ? uri.AbsolutePath
            : null;
    }

    private static string NormalizeWindowsDrivePath(string pathPart)
        => OperatingSystem.IsWindows()
            && pathPart.Length >= 3
            && pathPart[0] == '/'
            && char.IsAsciiLetter(pathPart[1])
            && pathPart[2] == ':'
            ? pathPart[1..]
            : pathPart;

    private static async ValueTask<bool> TryConnectAsync(string fullPath, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(fullPath), ct).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
