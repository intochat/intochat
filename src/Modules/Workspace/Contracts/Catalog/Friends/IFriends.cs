using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps;

public sealed record Friend(
    AccountId Account,
    BrainId Brain,
    string Name,
    DateTimeOffset Since,
    BrainPublicKeys? PublicKeys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelayHint = null);

public sealed record GroupInvite(BrainId Brain, ConversationId Conversation, string Title, AccountId By);

[JsonConverter(typeof(JsonStringEnumConverter<FriendRequestStatus>))]
[GenerateSerializer, Alias("friends.request-status")]
public enum FriendRequestStatus
{
    Pending = 0,
    Accepted = 1,
    Declined = 2,
    Cancelled = 3,
}

[GenerateSerializer, Alias("friends.request")]
public sealed record FriendRequest(
    [property: Id(0)] string RequestId,
    [property: Id(1)] AccountId FromAccount,
    [property: Id(2)] BrainId FromBrain,
    [property: Id(3)] string FromHandle,
    [property: Id(4)] string FromName,
    [property: Id(5)] AccountId ToAccount,
    [property: Id(6)] BrainId ToBrain,
    [property: Id(7)] string ToHandle,
    [property: Id(8)] DateTimeOffset CreatedAt,
    [property: Id(9)] FriendRequestStatus Status = FriendRequestStatus.Pending,
    [property: Id(10), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null,
    [property: Id(11), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BrainPublicKeys? FromPublicKeys = null,
    [property: Id(12), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FromRelayHint = null,
    [property: Id(13), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SignatureBase64 = null);

[GenerateSerializer, Alias("friends.handle-lookup")]
public sealed record FriendHandleLookup(
    [property: Id(0)] string Handle,
    [property: Id(1)] bool Found,
    [property: Id(2)] BrainId? Brain = null,
    [property: Id(3)] string? DisplayName = null,
    [property: Id(4)] bool AlreadyFriend = false,
    [property: Id(5)] bool HasPendingRequest = false);

// Facts of the roster. A neuron of the same brain that keeps something for a friend (a share, an offer, a seat in a room)
// reacts to them; the roster calls none of those neurons.
[DigitalBrain.Signal("friends.added")]
public sealed record FriendAdded(AccountId Account) : DigitalBrain.Signal;

[DigitalBrain.Signal("friends.removed")]
public sealed record FriendRemoved(AccountId Account) : DigitalBrain.Signal;

[DigitalBrain.Signal("friends.request-received")]
public sealed record FriendRequestReceived(string RequestId, AccountId FromAccount, string FromHandle) : DigitalBrain.Signal;

public static class FriendsDefaults
{
    public const string TypeName = "friends.links";
    public const string KeyPart = "friends";

    public static NeuronId Id(string brain) => new(new BrainId(brain), TypeName, KeyPart);
}

// A brain's friend roster, at "{brain}/friends" (stored neuron type "friends.links"). A friend is a link both people
// confirmed with a single-use code or an @handle mutual friend request.
[Shareable, NeuronAlias("friends"), DefaultNeuronType(FriendsDefaults.TypeName)]
public interface IFriends
{
    Task<Code> Mint();
    Task<Code> MintShortCode();
    Task<Friend> Redeem(Code code);
    Task Revoke(Code code);
    Task Unfriend(AccountId friend);
    Task<Friend[]> List();
    [Shared, DigitalBrain.Contracts.Interleaves] Task<bool> IsFriend(AccountId account);
    [DigitalBrain.Contracts.Interleaves, DigitalBrain.Contracts.ReadOnlyCall] Task<AccountId?> AccountOf(BrainId brain);
    [Shared] Task<Friend> Accepted(string codeHash, string name, BrainPublicKeys? publicKeys = null, string? relayHint = null);
    [Shared] Task Unfriended();
    // The invitations to friends' conversations are kept by the rooms index (IRooms.Conversations, "social.rooms"); the
    // roster hands on what it is told and answers from there (OWED.md).
    Task<GroupInvite[]> Groups();
    [Shared] Task Invited(GroupInvite group);
    [DigitalBrain.Contracts.ReadOnlyCall] Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<FriendHandleLookup> LookupHandle(string targetHandle);

    Task<FriendRequest> SendFriendRequest(string targetHandle, string? note = null);
    Task<Friend> AcceptFriendRequest(string requestId);
    Task DeclineFriendRequest(string requestId);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<FriendRequest[]> IncomingRequests();

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<FriendRequest[]> OutgoingRequests();

    [Shared] Task ReceiveFriendRequest(FriendRequest request);
    [Shared] Task FriendRequestAccepted(string requestId, Friend accepter);
    [Shared] Task FriendRequestDeclined(string requestId);
}

/// <summary>
/// Non-reentrant-safe lookup of persisted remote peer metadata from a brain's <see cref="IFriends"/> roster.
/// </summary>
public interface IFriendPeerDirectory
{
    Task<AccountId?> AccountOf(BrainId owner, BrainId peerBrain, CancellationToken ct = default);
}
