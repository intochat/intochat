using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Apps.Creator;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ReplayScript.ReplayHopSnapshot))]
[JsonSerializable(typeof(string))]
internal sealed partial class CreatorAppJson : JsonSerializerContext;
