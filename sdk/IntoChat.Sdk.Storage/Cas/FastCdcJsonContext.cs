using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Storage.Cas;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(InformationChunkEntry))]
[JsonSerializable(typeof(InformationManifest))]
[JsonSerializable(typeof(CasPutResult))]
public sealed partial class FastCdcJsonContext : JsonSerializerContext;
