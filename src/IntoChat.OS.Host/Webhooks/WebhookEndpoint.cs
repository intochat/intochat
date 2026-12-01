using DigitalBrain.Runtime.Http.Webhooks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace IntoChat.OS.Host.Webhooks;

// The one webhook route, POST /hooks/{connector}/{hook}, shared by the isolated hooks listener and (on a hosted kernel) the
// edge. Anything else answers 404 without touching the brain. The body is read within a budget and a size cap before any
// receiver sees it; payloads, secrets and receiver exceptions never become a response.
public static class WebhookEndpoint
{
    public const int MaxBodyBytes = 1_048_576;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);

    public static bool Matches(PathString path) => path.StartsWithSegments(WebhookRoutes.Prefix, StringComparison.Ordinal);

    public static async Task HandleAsync(HttpContext context, IEnumerable<IWebhookReceiver> receivers, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(receivers);
        context.Response.Headers.CacheControl = "no-store";
        var segments = context.Request.Path.Value?.Split('/', StringSplitOptions.None) ?? [];
        // "", "hooks", connector, hook
        if (segments.Length != 4 || segments[0].Length != 0 || "/" + segments[1] != WebhookRoutes.Prefix
            || !WebhookRoutes.IsSegment(segments[2]) || !WebhookRoutes.IsSegment(segments[3])
            || receivers.FirstOrDefault(r => string.Equals(r.Connector, segments[2], StringComparison.Ordinal)) is not { } receiver)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.Headers.Allow = "POST";
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var contentType)
            || !string.Equals(contentType.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        if (context.Request.ContentLength > MaxBodyBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        budget.CancelAfter(Budget);
        try
        {
            if (await ReadBodyAsync(context.Request.Body, budget.Token).ConfigureAwait(false) is not { } body)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, values) in context.Request.Headers)
            {
                // A repeated proof header must never fall through to the other proof.
                if (values.Count > 1 && (string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Signature", StringComparison.OrdinalIgnoreCase)))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                if (values.Count == 1 && values[0] is { } value) { headers[name] = value; }
            }

            var delivery = new WebhookDelivery(segments[2], segments[3], context.Request.Path.Value + context.Request.QueryString.Value, body, headers);
            var outcome = await receiver.ReceiveAsync(delivery, budget.Token).WaitAsync(budget.Token).ConfigureAwait(false);
            context.Response.StatusCode = outcome switch
            {
                WebhookOutcome.Accepted => StatusCodes.Status202Accepted,
                WebhookOutcome.Duplicate => StatusCodes.Status200OK,
                WebhookOutcome.Ignored => StatusCodes.Status204NoContent,
                WebhookOutcome.BadRequest => StatusCodes.Status400BadRequest,
                WebhookOutcome.Refused => StatusCodes.Status401Unauthorized,
                WebhookOutcome.Unknown => StatusCodes.Status404NotFound,
                _ => StatusCodes.Status503ServiceUnavailable,
            };
        }
        catch (BadHttpRequestException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
        }
        catch (Exception error)
        {
            logger.LogDebug(error, "A webhook delivery to {Connector} failed.", segments[2]);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    // WaitAsync enforces the deadline even for a transport that ignores cancellation; such a pending read keeps its own buffer.
    private static async Task<byte[]?> ReadBodyAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        using var body = new MemoryStream();
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaxBodyBytes - body.Length + 1)), cancellationToken)
                .AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (read == 0) { return body.ToArray(); }
            if (body.Length + read > MaxBodyBytes) { return null; }
            body.Write(buffer, 0, read);
        }
    }
}
