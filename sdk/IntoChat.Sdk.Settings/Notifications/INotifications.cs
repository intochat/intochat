using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Settings.Notifications;

[Capability("notifications", 1)]
[NeuronAlias("notifications.slot")]
public interface INotifications
{
    Task<JsonElement> Notify(string title, string body, string priority, CancellationToken ct);
}
