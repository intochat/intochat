using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("friends.friend")]
public sealed record Friend(
    [property: Id(0)] AccountId Account,
    [property: Id(1)] BrainId Brain,
    [property: Id(2)] string Name,
    [property: Id(3)] DateTimeOffset Since,
    [property: Id(4)] BrainPublicKeys? PublicKeys = null,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelayHint = null,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null,
    // The thread this friendship talks in, as a ThreadRef wire ("host|conversations/id"). Written when the
    // DM is created or adopted, so a friend is never matched to a thread by its title.
    [property: Id(7), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DirectThread = null);

[GenerateSerializer, Alias("friends.entry")]
public sealed record FriendEntryDto(
    [property: Id(0)] AccountId Account,
    [property: Id(1)] BrainId Brain,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string? Handle,
    [property: Id(4)] DateTimeOffset Since,
    [property: Id(5)] string? DirectThreadId,
    [property: Id(6)] bool HasPublicKeys,
    [property: Id(7), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null);

[GenerateSerializer, Alias("friends.active-code")]
public sealed record ActiveFriendCodeDto(
    [property: Id(0)] string Code,
    [property: Id(1)] DateTimeOffset ExpiresAt,
    [property: Id(2)] bool IsShortCode);

[GenerateSerializer, Alias("friends.directory-snapshot")]
public sealed record FriendsDirectoryDto(
    [property: Id(0)] string? OwnHandle,
    [property: Id(1)] string OwnDisplayName,
    [property: Id(2)] FriendEntryDto[] Friends,
    [property: Id(3)] FriendRequest[] IncomingRequests,
    [property: Id(4)] FriendRequest[] OutgoingRequests,
    [property: Id(5)] ActiveFriendCodeDto[] ActiveCodes);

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
    [property: Id(13), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SignatureBase64 = null,
    [property: Id(14), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FromAvatarUrl = null);

[GenerateSerializer, Alias("friends.handle-lookup")]
public sealed record FriendHandleLookup(
    [property: Id(0)] string Handle,
    [property: Id(1)] bool Found,
    [property: Id(2)] BrainId? Brain = null,
    [property: Id(3)] string? DisplayName = null,
    [property: Id(4)] bool AlreadyFriend = false,
    [property: Id(5)] bool HasPendingRequest = false,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null);

[GenerateSerializer, Alias("friends.handle-search")]
public sealed record FriendHandleSearch(string Prefix, FriendHandleLookup[] Results);

// Facts of the roster. A neuron of the same brain that keeps something for a friend (a share, an offer, a seat in a room)
// reacts to them; the roster calls none of those neurons.
[DigitalBrain.Signal("friends.added")]
public sealed record FriendAdded(AccountId Account) : DigitalBrain.Signal;

[DigitalBrain.Signal("friends.removed")]
public sealed record FriendRemoved(AccountId Account) : DigitalBrain.Signal;

[DigitalBrain.Signal("friends.request-received")]
public sealed record FriendRequestReceived(string RequestId, AccountId FromAccount, string FromHandle) : DigitalBrain.Signal;

[DigitalBrain.Signal("friends.changed")]
public sealed record FriendsChanged(string Action, string? SubjectId = null) : DigitalBrain.Signal;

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
    [Shared] Task<Friend> Accepted(string codeHash, string name, BrainPublicKeys? publicKeys = null, string? relayHint = null, string? avatarUrl = null);
    [Shared] Task Unfriended();
    [DigitalBrain.Contracts.ReadOnlyCall] Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<FriendsDirectoryDto> GetDirectory(CancellationToken ct = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<FriendHandleLookup> LookupHandle(string targetHandle);

    // People whose public handle starts with the typed prefix: finding someone should not need the exact spelling.
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<FriendHandleSearch> SearchHandles(string prefix, int take = 10);

    Task<FriendRequest> SendFriendRequest(string targetHandle, string? note = null);
    Task<Friend> AcceptFriendRequest(string requestId);

    /// <summary>Records the thread this friendship talks in, so the roster never guesses it from a title.</summary>
    Task LinkDirectThread(AccountId friend, string thread);
    Task DeclineFriendRequest(string requestId);
    Task CancelFriendRequest(string requestId, CancellationToken ct = default);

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
