using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Contracts;

namespace IntoChat.OS.Modules.Apps.Notifications;

[Capability("notifications", 1)]
[NeuronAlias("notifications.slot")]
public interface INotifications
{
    Task<JsonElement> Notify(string title, string body, string priority, CancellationToken ct);
}
