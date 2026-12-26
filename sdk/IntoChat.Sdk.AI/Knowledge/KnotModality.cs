using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI.Knowledge;

[JsonConverter(typeof(JsonStringEnumConverter<KnotModality>))]
public enum KnotModality : byte
{
    Text = 0,
    Image = 1,
    Audio = 2,
    Video = 3,
    Context = 4,
    Timestamp = 5,
    ToolBinding = 6,
    StablePattern = 7,
    StructuralRef = 8,
}
