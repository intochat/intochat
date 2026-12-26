using IntoChat;
using IntoChat.Sdk.Identity;
using System.Runtime.InteropServices;
using System.Text.Json;
using Orleans;
using Orleans.Serialization.Cloning;

namespace IntoChat.Sdk.Orleans;

[GenerateSerializer, Alias("db.json-element")]
public struct JsonElementSurrogate
{
    [Id(0)] public byte[]? Utf8;
}

[RegisterCopier]
public sealed class JsonElementCopier : IDeepCopier<JsonElement>
{
    public JsonElement DeepCopy(JsonElement input, CopyContext context) => input;
}

[RegisterConverter]
public sealed class JsonElementSurrogateConverter : IConverter<JsonElement, JsonElementSurrogate>
{
    public JsonElement ConvertFromSurrogate(in JsonElementSurrogate surrogate) => Parse(surrogate.Utf8);

    public JsonElementSurrogate ConvertToSurrogate(in JsonElement value) => new() { Utf8 = Utf8(value) };

    public static byte[]? Utf8(JsonElement value)
        => value.ValueKind == JsonValueKind.Undefined ? null : JsonMarshal.GetRawUtf8Value(value).ToArray();

    public static JsonElement Parse(byte[]? utf8)
        => utf8 is null ? default : JsonElement.Parse(utf8);
}
