using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Modules.Passenger;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PassengerSession))]
[JsonSerializable(typeof(PassengerIdeState))]
internal sealed partial class PassengerJsonContext : JsonSerializerContext;
