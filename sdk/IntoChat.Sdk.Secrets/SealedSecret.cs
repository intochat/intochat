using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Secrets;

public sealed record SealedSecret
{
    [JsonPropertyName("cipher")]
    public required string Cipher { get; init; }

    [JsonPropertyName("keyId")]
    public required string KeyId { get; init; }
}
