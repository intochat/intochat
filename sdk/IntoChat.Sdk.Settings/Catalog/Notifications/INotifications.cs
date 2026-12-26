using System.Text.Json;
using IntoChat.Contracts;

namespace IntoChat.Apps.Notifications;

[Capability("notifications", 1)]
[NeuronAlias("notifications.slot")]
public interface INotifications
{
    Task<JsonElement> Notify(string title, string body, string priority, CancellationToken ct);
}
