using Orleans.Concurrency;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.Identity.Friends;

[GenerateSerializer, Alias("friends.friend")]
public sealed record Friend(
    [property: Id(0)] AccountId Account,
    [property: Id(1)] BrainId Brain,
    [property: Id(2)] string Name,
    [property: Id(3)] DateTimeOffset Since,
    [property: Id(4)] BrainPublicKeys? PublicKeys = null,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelayHint = null,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null,
    [property: Id(7), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DirectThread = null);

[IntoChat.Signal("friends.added")]
public sealed record FriendAdded(AccountId Account) : DigitalBrain.Signal;

[IntoChat.Signal("friends.removed")]
public sealed record FriendRemoved(AccountId Account) : DigitalBrain.Signal;

[IntoChat.Signal("friends.changed")]
public sealed record FriendsChanged(string Action, string? SubjectId = null) : DigitalBrain.Signal;

public static class FriendsDefaults
{
    public const string TypeName = "friends.links";
    public const string KeyPart = "friends";

    public static NeuronId Id(string brain) => new(new BrainId(brain), TypeName, KeyPart);
}

[Shareable, NeuronAlias("friends"), DefaultNeuronType(FriendsDefaults.TypeName)]
public interface IFriends
{
    Task<Code> Mint();
    Task<Code> MintShortCode();
    Task<Friend> Redeem(Code code);
    Task Revoke(Code code);
    Task Unfriend(AccountId friend);
    [ReadOnly] Task<Friend[]> List();
    [Shared, ReadOnly, AlwaysInterleave] Task<bool> IsFriend(AccountId account);
    [ReadOnly, AlwaysInterleave] Task<AccountId?> AccountOf(BrainId brain);
    [Shared] Task<Friend> Accepted(string codeHash, string name, BrainPublicKeys? publicKeys = null, string? relayHint = null, string? avatarUrl = null);
    [Shared] Task Unfriended();
    Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default);
}

public interface IFriendPeerDirectory
{
    Task<AccountId?> AccountOf(BrainId owner, BrainId peerBrain, CancellationToken ct = default);
}
