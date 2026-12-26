using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Storage;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Settings.Notifications;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IBrainNotifications : INeuron
{
    public const string TypeName = "os.notifications";
    public const string DefaultKey = "default";

    Task<NotificationReceipt> SendAsync(NotificationRequest request, CancellationToken ct = default);

    [ReadOnly]
    Task<NotificationItem[]> ListAsync(bool unreadOnly = false, int limit = 50, CancellationToken ct = default);

    Task MarkReadAsync(string notificationId, CancellationToken ct = default);
}
