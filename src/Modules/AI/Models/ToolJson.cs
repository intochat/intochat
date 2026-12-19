using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models;

internal sealed record InferenceOverride(string? Model, float? Temperature, float? TopP, string? Reasoning, int? MaxOutputTokens, string? Persona)
{
    public static InferenceOverride? Parse(string json)
    {
        try { return JsonSerializer.Deserialize(json, AiInferenceJson.Default.InferenceOverride); }
        catch (JsonException) { return null; }
    }
}

internal static class ToolJson
{
    public static JsonTypeInfo Type<T>() => AIJsonUtilities.DefaultOptions.GetTypeInfo(typeof(T));

    public static string Serialize(object? value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            JsonSerializer.Serialize(writer, value, Type<object>());
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
