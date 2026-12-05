using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Invocation;

namespace IntoChat.OS.Modules.Apps;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(FriendsRecord))]
[JsonSerializable(typeof(PendingFriendCode))]
[JsonSerializable(typeof(Friend))]
[JsonSerializable(typeof(Friend[]))]
[JsonSerializable(typeof(GroupInvite))]
[JsonSerializable(typeof(GroupInvite[]))]
[JsonSerializable(typeof(BrainPublicKeys))]
[JsonSerializable(typeof(FriendRequestStatus))]
[JsonSerializable(typeof(FriendRequest))]
[JsonSerializable(typeof(FriendRequest[]))]
[JsonSerializable(typeof(FriendHandleLookup))]
[JsonSerializable(typeof(FriendEntryDto))]
[JsonSerializable(typeof(FriendEntryDto[]))]
[JsonSerializable(typeof(ActiveFriendCodeDto))]
[JsonSerializable(typeof(ActiveFriendCodeDto[]))]
[JsonSerializable(typeof(FriendsDirectoryDto))]
[JsonSerializable(typeof(FriendsChanged))]
[JsonSerializable(typeof(FriendAdded))]
[JsonSerializable(typeof(FriendRemoved))]
[JsonSerializable(typeof(FriendRequestReceived))]
internal sealed partial class FriendsJson : JsonSerializerContext;
