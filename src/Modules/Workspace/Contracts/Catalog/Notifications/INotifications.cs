using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Notifications;

[Capability("notifications", 1)]
[NeuronAlias("notifications.slot")]
public interface INotifications
{
    Task<JsonElement> Notify(string title, string body, string priority, CancellationToken ct);
}
