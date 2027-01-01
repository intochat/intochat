using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI.Devices;

[GenerateSerializer, Alias("devices.runtime-id"), JsonConverter(typeof(RuntimeIdJsonConverter))]
public readonly record struct RuntimeId([property: Id(0)] string Value)
{
    public static readonly RuntimeId Ollama = new("ollama");
    public static readonly RuntimeId FoundryLocal = new("foundry-local");
    public static readonly RuntimeId AppleMlx = new("apple-mlx");
    public static readonly RuntimeId NvidiaSpark = new("nvidia-spark");
    public static readonly RuntimeId OnnxInProcess = new("onnx-inprocess");
    public static readonly RuntimeId SherpaOnnx = new("sherpa-onnx");
    public static readonly RuntimeId LlamaCpp = new("llama-cpp");
    public static readonly RuntimeId Cloud = new("cloud");

    public static RuntimeId OpenAiCompat(string name) => new($"openai-compat:{name}");

    public override string ToString() => Value ?? string.Empty;
}

[GenerateSerializer, Alias("devices.runtime-status")]
public sealed record RuntimeStatus([property: Id(0)] RuntimeId Id, [property: Id(1)] bool Reachable, [property: Id(2)] string? Version, [property: Id(3)] Uri? Endpoint);

public sealed class RuntimeIdJsonConverter : JsonConverter<RuntimeId>
{
    public override RuntimeId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? string.Empty);

    public override void Write(Utf8JsonWriter writer, RuntimeId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.Value ?? string.Empty);

    public override RuntimeId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? string.Empty);

    public override void WriteAsPropertyName(Utf8JsonWriter writer, RuntimeId value, JsonSerializerOptions options)
        => writer.WritePropertyName(value.Value ?? string.Empty);
}
