using DigitalBrain;
using System.Buffers;
using System.Text.Json;

namespace DigitalBrain.Capabilities.Http;

public static class HttpAsks
{
    public static Ask GetJson(this Asks<IHttpRead> http, string url, string? key = null) =>
        Get(http, nameof(IHttpRead.GetJson), url, key);

    public static Ask GetText(this Asks<IHttpRead> http, string url, string? key = null) =>
        Get(http, nameof(IHttpRead.GetText), url, key);

    private static Ask Get(Asks<IHttpRead> http, string operation, string url, string? key)
    {
        ArgumentNullException.ThrowIfNull(url);
        var buffer = new ArrayBufferWriter<byte>(url.Length + 16);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("url"u8, url);
            writer.WriteEndObject();
            writer.Flush();
        }

        return http.Call(operation, key ?? url, JsonElement.Parse(buffer.WrittenSpan)) with { Repeatable = true };
    }
}
