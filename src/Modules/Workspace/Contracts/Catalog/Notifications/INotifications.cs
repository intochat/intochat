using System.Text.Json;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.Notifications;

[Capability("notifications", 1)]
[NeuronAlias("notifications.slot")]
public interface INotifications
{
    Task<JsonElement> Notify(string title, string body, string priority, CancellationToken ct);
}
