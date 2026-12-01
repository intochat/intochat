using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Linear;

[JsonSerializable(typeof(string))]
internal sealed partial class LinearJson : JsonSerializerContext;
