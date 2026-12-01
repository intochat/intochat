namespace IntoChat.OS.Host.Webhooks;

// One delivery to POST /hooks/{connector}/{hook}: the raw body and the request's single-valued headers (case-insensitive).
public sealed record WebhookDelivery(string Connector, string Hook, string PathAndQuery, byte[] Body, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

// How the route answers: Accepted 202, Duplicate 200, Ignored 204, BadRequest 400, Refused 401, Unknown 404, Unavailable 503.
public enum WebhookOutcome { Accepted, Duplicate, Ignored, BadRequest, Refused, Unknown, Unavailable }

// A connector's side of the hooks route: it resolves the hook to its connection, admits the delivery (the connection's own
// secret, or a forwarding service assertion) and applies it. A module registers one per connector it owns.
public interface IWebhookReceiver
{
    string Connector { get; }

    Task<WebhookOutcome> ReceiveAsync(WebhookDelivery delivery, CancellationToken cancellationToken);
}
