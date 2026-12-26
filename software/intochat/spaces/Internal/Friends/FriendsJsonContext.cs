using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Software.Spaces.Internal.Friends;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FriendsRecord))]
[JsonSerializable(typeof(PendingFriendCode))]
[JsonSerializable(typeof(Friend))]
[JsonSerializable(typeof(Friend[]))]
[JsonSerializable(typeof(BrainPublicKeys))]
[JsonSerializable(typeof(FriendsChanged))]
[JsonSerializable(typeof(FriendAdded))]
[JsonSerializable(typeof(FriendRemoved))]
internal sealed partial class FriendsJsonContext : JsonSerializerContext;
