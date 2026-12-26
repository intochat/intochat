using IntoChat.Sdk.AI.Models;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI;

[Flags, JsonConverter(typeof(JsonStringEnumConverter<Abilities>))]
public enum Abilities
{
    None = 0, Text = 1, Tools = 2, Vision = 4, Reasoning = 8,
    StructuredOutput = 16, Hear = 32, Speak = 64, Talk = 128, Embed = 256, Image = 512,
}
