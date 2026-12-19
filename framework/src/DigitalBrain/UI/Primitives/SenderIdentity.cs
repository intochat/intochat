using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public enum SenderKind
{
    Self,
    Human,
    Agent,
}

public sealed record SenderIdentity(
    string AccountId,
    string DisplayName,
    SenderKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RoomScoped = false);
