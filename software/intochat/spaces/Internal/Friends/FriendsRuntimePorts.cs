using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Software.Spaces.Internal.Friends;

internal sealed class FriendsRuntimePorts(
    IBrainKeySigner? keySigner = null,
    IBrainKeyDirectory? keyDirectory = null,
    IResourceGrantStore? resourceGrants = null,
    IBrainRelayClientProvider? relayProvider = null,
    IBrainRelayClient? relayClient = null,
    CallerAuthority? callerAuthority = null)
{
    public IBrainKeySigner? KeySigner => keySigner;
    public IBrainKeyDirectory? KeyDirectory => keyDirectory;
    public IResourceGrantStore? ResourceGrants => resourceGrants;
    public IBrainRelayClientProvider? RelayProvider => relayProvider;
    public IBrainRelayClient? RelayClient => relayClient;
    public CallerAuthority? CallerAuthority => callerAuthority;
}

internal sealed class FriendsFriendCheck(INeuronProxies proxies) : IFriendCheck, IFriendPeerDirectory
{
    public Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default)
        => proxies.Get<IFriends>(FriendsDefaults.Id(owner.Value)).IsFriend(new AccountId(account));

    public Task<AccountId?> AccountOf(BrainId owner, BrainId peerBrain, CancellationToken ct = default)
        => proxies.Get<IFriends>(FriendsDefaults.Id(owner.Value)).AccountOf(peerBrain);
}

internal sealed class SpacesBrainOwners(IIdentity? identity = null) : IBrainOwners
{
    public async Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
        => identity is null ? null : (await identity.OwnerOfBrain(brain.Value, cancellationToken))?.AccountId;
}
