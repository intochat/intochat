using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Invocation;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, Converters = [typeof(BrainIdJsonConverter), typeof(NeuronIdJsonConverter)])]
[JsonSerializable(typeof(RuntimeInvocation))]
[JsonSerializable(typeof(BrainEnvelope))]
[JsonSerializable(typeof(BrainPublicKeys))]
[JsonSerializable(typeof(Gap))]
[JsonSerializable(typeof(NeuronId))]
[JsonSerializable(typeof(BrainId))]
[JsonSerializable(typeof(string?[]))]
[JsonSerializable(typeof(byte[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(Guid))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonDocument))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(Dictionary<string, string?>))]
[JsonSerializable(typeof(object?[]))]
internal sealed partial class RuntimeJsonContext : JsonSerializerContext;
