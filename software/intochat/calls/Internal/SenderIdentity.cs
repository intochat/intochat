using System.Text.Json.Serialization;

namespace IntoChat.Software.Calls.Internal;

internal enum SenderKind
{
    Self,
    Human,
    Agent,
}

internal sealed record SenderIdentity(
    string AccountId,
    string DisplayName,
    SenderKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RoomScoped = false);
