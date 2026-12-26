using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Friends;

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
