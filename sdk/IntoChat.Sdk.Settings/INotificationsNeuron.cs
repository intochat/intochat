using Orleans.Concurrency;
using Orleans;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Settings;

[Shared]
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface INotificationsInbox : IBrainNotifications, IGrainWithStringKey
{
    const string TypeName = "notifications.inbox";
    const string DefaultKey = "inbox";

    static NeuronId Key(string brainId) => new(new BrainId(brainId), TypeName, DefaultKey);

    Task ClearAsync(CancellationToken cancellationToken = default);

    [ReadOnly]
    Task<int> UnreadCountAsync(CancellationToken cancellationToken = default);
}
