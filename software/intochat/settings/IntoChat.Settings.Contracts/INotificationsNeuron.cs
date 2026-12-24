using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Notifications;

[Shared]
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface INotificationsInbox : IntoChat.Sdk.IBrainNotifications, Orleans.IGrainWithStringKey
{
    const string TypeName = "notifications.inbox";
    const string DefaultKey = "inbox";

    static NeuronId Key(string brainId) => new(new BrainId(brainId), TypeName, DefaultKey);

    Task ClearAsync(CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly]
    Task<int> UnreadCountAsync(CancellationToken cancellationToken = default);
}
