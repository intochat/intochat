namespace IntoChat.OS.Host.Webhooks;

public sealed record WebhookDelivery(string Connector, string Hook, string PathAndQuery, byte[] Body, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

public enum WebhookOutcome { Accepted, Duplicate, Ignored, BadRequest, Refused, Unknown, Unavailable }

public interface IWebhookReceiver
{
    string Connector { get; }

    Task<WebhookOutcome> ReceiveAsync(WebhookDelivery delivery, CancellationToken cancellationToken);
}
