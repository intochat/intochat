using IntoChat.Host.Http.Webhooks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace IntoChat.Host.Webhooks;

internal static partial class WebhookEndpoint
{
    public const int MaxBodyBytes = 1024 * 1024;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    public static bool Matches(PathString path) => path.StartsWithSegments(WebhookRoutes.Prefix, StringComparison.Ordinal);

    public static async Task HandleAsync(HttpContext context, IEnumerable<IWebhookReceiver> receivers, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(receivers);
        context.Response.Headers.CacheControl = "no-store";
        var segments = context.Request.Path.Value?.Split('/', StringSplitOptions.None) ?? [];
        if (!TryValidateRequest(context, segments, receivers, out var receiver)) { return; }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        budget.CancelAfter(Budget);
        await DispatchValidatedAsync(context, segments, receiver, logger, budget.Token).ConfigureAwait(false);
    }

    private static async Task DispatchValidatedAsync(HttpContext context, string[] segments, IWebhookReceiver receiver, ILogger logger, CancellationToken ct)
    {
        try
        {
            if (await ReadBoundedBytesAsync(context.Request.Body, MaxBodyBytes, ct).ConfigureAwait(false) is not { } body)
            { context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge; return; }
            if (ReadProofHeaders(context) is not { } headers)
            { context.Response.StatusCode = StatusCodes.Status400BadRequest; return; }
            var delivery = new WebhookDelivery(segments[2], segments[3], context.Request.Path.Value + context.Request.QueryString.Value, body, headers);
            context.Response.StatusCode = MapOutcome(await receiver.ReceiveAsync(delivery, ct).WaitAsync(ct).ConfigureAwait(false));
        }
        catch (BadHttpRequestException) { context.Response.StatusCode = StatusCodes.Status400BadRequest; }
        catch (Exception error) { LogDeliveryFailed(logger, error, segments[2]); context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable; }
    }

    private static bool TryValidateRequest(HttpContext context, string[] segments, IEnumerable<IWebhookReceiver> receivers, out IWebhookReceiver receiver)
    {
        receiver = null!;
        if (segments.Length != 4 || segments[0].Length != 0 || "/" + segments[1] != WebhookRoutes.Prefix
            || !WebhookRoutes.IsSegment(segments[2]) || !WebhookRoutes.IsSegment(segments[3])
            || receivers.FirstOrDefault(r => string.Equals(r.Connector, segments[2], StringComparison.Ordinal)) is not { } found)
        { context.Response.StatusCode = StatusCodes.Status404NotFound; return false; }
        if (!TryValidateMethodAndBodyHeaders(context)) { return false; }
        receiver = found;
        return true;
    }

    private static bool TryValidateMethodAndBodyHeaders(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method)) { context.Response.Headers.Allow = "POST"; context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed; return false; }
        if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var contentType)
            || !string.Equals(contentType.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase))
        { context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType; return false; }
        if (context.Request.ContentLength > MaxBodyBytes) { context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge; return false; }
        return true;
    }

    private static Dictionary<string, string>? ReadProofHeaders(HttpContext context)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in context.Request.Headers)
        {
            if (values.Count > 1 && (string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Signature", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }
            if (values.Count == 1 && values[0] is { } value) { headers[name] = value; }
        }
        return headers;
    }

    private static int MapOutcome(WebhookOutcome outcome) => outcome switch
    {
        WebhookOutcome.Accepted => StatusCodes.Status202Accepted,
        WebhookOutcome.Duplicate => StatusCodes.Status200OK,
        WebhookOutcome.Ignored => StatusCodes.Status204NoContent,
        WebhookOutcome.BadRequest => StatusCodes.Status400BadRequest,
        WebhookOutcome.Refused => StatusCodes.Status401Unauthorized,
        WebhookOutcome.Unknown => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status503ServiceUnavailable,
    };

    private static async Task<byte[]?> ReadBoundedBytesAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[Math.Min(8192, maxBytes + 1)];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) { return buffer.ToArray(); }
            if (buffer.Length + read > maxBytes) { return null; }
            buffer.Write(chunk, 0, read);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "A webhook delivery to {Connector} failed.")]
    private static partial void LogDeliveryFailed(ILogger logger, Exception error, string connector);
}
