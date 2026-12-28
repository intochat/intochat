using IntoChat.Sdk.AI.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI;

[GenerateSerializer, Alias("ai.model-id"), JsonConverter(typeof(ModelIdJsonConverter))]
public readonly record struct ModelId([property: Id(0)] string Value)
{
    public override string ToString() => Value ?? string.Empty;
}

public sealed class ModelIdJsonConverter : JsonConverter<ModelId>
{
    public override ModelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetString() ?? string.Empty);
    public override void Write(Utf8JsonWriter writer, ModelId value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value ?? string.Empty);
    public override ModelId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetString() ?? string.Empty);
    public override void WriteAsPropertyName(Utf8JsonWriter writer, ModelId value, JsonSerializerOptions options) => writer.WritePropertyName(value.Value ?? string.Empty);
}

[JsonConverter(typeof(JsonStringEnumConverter<Where>))]
public enum Where { Device, Server, Cloud }

[GenerateSerializer, Alias("ai.model-price")]
public sealed record ModelPrice(
    [property: Id(0)] decimal InputPerMTok,
    [property: Id(1)] decimal OutputPerMTok,
    [property: Id(2)] decimal? CachedInputPerMTok = null,
    [property: Id(3)] decimal? ReasoningPerMTok = null);

[GenerateSerializer, Alias("ai.model-card")]
public sealed record ModelCard(
    [property: Id(0)] ModelId Id,
    [property: Id(1)] AiProvider Provider,
    [property: Id(2)] string Family,
    [property: Id(3)] string Name,
    [property: Id(4)] Where Where,
    [property: Id(5)] ModelAbilities Can,
    [property: Id(6)] ModelRole DefaultRole,
    [property: Id(7)] ModelPrice? Price = null,
    [property: Id(8)] long? Bytes = null,
    [property: Id(9)] int? ContextWindowTokens = null)
{
    [Id(10)] public string LicenseSpdx { get; init; } = "Apache-2.0";
    [Id(11)] public DistributionZone Zone { get; init; } = DistributionZone.PostInstallVerified;
    [Id(12)] public bool IsUncensored { get; init; }
}

public static class ModelCards
{
    public static string IconKey(this ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card.Provider switch
        {
            AiProvider.FoundryLocal or AiProvider.AzureFoundry => "provider:foundry",
            AiProvider.TypeSafe or AiProvider.Host => "brand:intochat",
            AiProvider.LlamaCpp => "provider:llamacpp",
            AiProvider.GeminiCli => "provider:geminicli",
            _ => "provider:" + card.Provider.ToString().ToLowerInvariant(),
        };
    }
}
