using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Friends;

/// <summary>Strongly-typed deep-link / navigation payload for <see cref="FriendsApp"/> (<c>app.friends</c>).</summary>
public sealed record FriendsNavArgs(
    string? Tab = null,
    string? Handle = null,
    string? Code = null);

public sealed record FriendsAppState(
    string Tab = "friends", // "friends" | "requests" | "codes"
    Friend[]? Friends = null,
    FriendRequest[]? IncomingRequests = null,
    FriendRequest[]? OutgoingRequests = null,
    string HandleQuery = "",
    string RequestNote = "",
    FriendHandleLookup? LookupResult = null,
    string? GeneratedCode = null,
    DateTimeOffset? GeneratedCodeExpiresAt = null,
    string RedeemCodeInput = "",
    Dictionary<string, string>? FriendDmIds = null,
    string? ActiveDmTitle = null,
    string? ActiveDmUri = null,
    string? ShareTargetAccount = null,
    ExperienceManifest[]? ShareableExperiences = null,
    string? Status = null,
    string? Error = null)
{
    public FriendsAppState() : this(Tab: "friends") { }
}

[Signal("friends.open")] public sealed record FriendsOpen(string? Input = null, string? View = null, string? Section = null) : Signal;
[Signal("friends.refresh")] public sealed record FriendsRefresh : Signal;
[Signal("friends.set-tab")] public sealed record FriendsSetTab(string? Tab = null) : Signal;
[Signal("friends.edit-handle")] public sealed record FriendsEditHandle(string? Value = null) : Signal;
[Signal("friends.edit-note")] public sealed record FriendsEditNote(string? Value = null) : Signal;
[Signal("friends.lookup-handle")] public sealed record FriendsLookupHandle(string? Handle = null) : Signal;
[Signal("friends.send-request")] public sealed record FriendsSendRequest(string? Handle = null, string? Note = null) : Signal;
[Signal("friends.accept-request")] public sealed record FriendsAcceptRequest(string? RequestId = null) : Signal;
[Signal("friends.decline-request")] public sealed record FriendsDeclineRequest(string? RequestId = null) : Signal;
[Signal("friends.mint-code")] public sealed record FriendsMintCode : Signal;
[Signal("friends.edit-redeem-code")] public sealed record FriendsEditRedeemCode(string? Value = null) : Signal;
[Signal("friends.redeem-code")] public sealed record FriendsRedeemCode(string? Code = null) : Signal;
[Signal("friends.unfriend")] public sealed record FriendsUnfriend(string? Account = null) : Signal;
[Signal("friends.open-dm")] public sealed record FriendsOpenDm(string? Account = null) : Signal;
[Signal("friends.begin-share-experience")] public sealed record FriendsBeginShareExperience(string? Account = null) : Signal;
[Signal("friends.share-experience")] public sealed record FriendsShareExperience(string? Account = null, string? ExperienceId = null) : Signal;
[Signal("friends.cancel-share")] public sealed record FriendsCancelShare : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(FriendsNavArgs))]
[JsonSerializable(typeof(FriendsAppState))]
[JsonSerializable(typeof(FriendsOpen))]
[JsonSerializable(typeof(FriendsRefresh))]
[JsonSerializable(typeof(FriendsSetTab))]
[JsonSerializable(typeof(FriendsEditHandle))]
[JsonSerializable(typeof(FriendsEditNote))]
[JsonSerializable(typeof(FriendsLookupHandle))]
[JsonSerializable(typeof(FriendsSendRequest))]
[JsonSerializable(typeof(FriendsAcceptRequest))]
[JsonSerializable(typeof(FriendsDeclineRequest))]
[JsonSerializable(typeof(FriendsMintCode))]
[JsonSerializable(typeof(FriendsEditRedeemCode))]
[JsonSerializable(typeof(FriendsRedeemCode))]
[JsonSerializable(typeof(FriendsUnfriend))]
[JsonSerializable(typeof(FriendsOpenDm))]
[JsonSerializable(typeof(FriendsBeginShareExperience))]
[JsonSerializable(typeof(FriendsShareExperience))]
[JsonSerializable(typeof(FriendsCancelShare))]
internal sealed partial class FriendsAppJsonContext : JsonSerializerContext;
