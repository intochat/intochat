using IntoChat.Sdk.Identity.Relay;
using System.Net;
using System.Net.WebSockets;

namespace IntoChat.Invocation;

internal static class RelayBackoff
{
    public static TimeSpan ComputeDelay(BrainRelayClientOptions options, int attempt)
    {
        var initial = options.InitialReconnectDelay > TimeSpan.Zero ? options.InitialReconnectDelay : TimeSpan.FromSeconds(1);
        var max = options.MaxReconnectDelay >= initial ? options.MaxReconnectDelay : initial;
        var exponent = Math.Clamp(attempt - 1, 0, 10);
        var cappedMs = Math.Min(initial.TotalMilliseconds * Math.Pow(2, exponent), max.TotalMilliseconds);
        var jitterFactor = Math.Clamp(options.JitterFactor, 0.0, 0.5);
        if (jitterFactor > 0.0)
        {
            var sample = Math.Clamp(options.NextRandomDouble?.Invoke() ?? Random.Shared.NextDouble(), 0.0, 1.0);
            cappedMs = Math.Max(1.0, cappedMs * (1.0 + ((sample * 2.0) - 1.0) * jitterFactor));
        }
        return TimeSpan.FromMilliseconds(cappedMs);
    }

    public static async Task DelayAsync(BrainRelayClientOptions options, TimeProvider timeProvider, int attempt, CancellationToken ct)
    {
        var delay = ComputeDelay(options, attempt);
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, timeProvider, ct).ConfigureAwait(false);
        }
    }

    public static Uri ToWebSocketUri(Uri httpUri)
    {
        var builder = new UriBuilder(httpUri)
        {
            Scheme = string.Equals(httpUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
        };
        return builder.Uri;
    }

    public static bool IsWebSocketAuthFailure(Exception error) => error switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => true,
        WebSocketException { InnerException: HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } } => true,
        _ => false,
    };

    public static bool IsWebSocketUpgradeRejected(Exception error) => error switch
    {
        HttpRequestException httpEx => IsUpgradeRejectedStatus(httpEx.StatusCode),
        WebSocketException { InnerException: HttpRequestException innerHttp } => IsUpgradeRejectedStatus(innerHttp.StatusCode),
        WebSocketException { InnerException: null, WebSocketErrorCode: WebSocketError.NotAWebSocket or WebSocketError.UnsupportedProtocol or WebSocketError.UnsupportedVersion } => true,
        _ => false,
    };

    private static bool IsUpgradeRejectedStatus(HttpStatusCode? statusCode)
        => statusCode is HttpStatusCode.BadRequest
            or HttpStatusCode.NotFound
            or HttpStatusCode.MethodNotAllowed
            or HttpStatusCode.UpgradeRequired
            or HttpStatusCode.NotImplemented;
}
