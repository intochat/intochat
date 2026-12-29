using System.Buffers;
using System.Text.Json;

namespace IntoChat.Software.UI.Internal;

internal static class ViewArgs
{
    public const string By = "by";
    public const string Value = "value";

    public static void RequireUnreserved(JsonElement? args)
    {
        if (args is not { ValueKind: JsonValueKind.Object } given) { return; }
        foreach (var member in given.EnumerateObject())
        {
            if (string.Equals(member.Name, By, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A view's command cannot declare \"by\": only the edge names who acted.");
            }
        }
    }

    public static JsonElement Stamped(JsonElement? args, string? value, string? by)
    {
        var joined = value is null ? args : WithValue(args, value);
        if (joined is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) } positional) { return positional; }

        var buffer = new ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            if (joined is { ValueKind: JsonValueKind.Object } given)
            {
                foreach (var member in given.EnumerateObject())
                {
                    if (!string.Equals(member.Name, By, StringComparison.OrdinalIgnoreCase))
                    {
                        member.WriteTo(writer);
                    }
                }
            }
            if (by is not null)
            {
                writer.WriteString(By, by);
            }
            writer.WriteEndObject();
        }

        return JsonElement.Parse(buffer.WrittenSpan);
    }

    public static JsonElement WithValue(JsonElement? args, string value)
    {
        RequireUnreserved(args);
        var buffer = new ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            if (args is { ValueKind: JsonValueKind.Array } array)
            {
                writer.WriteStartArray();
                foreach (var item in array.EnumerateArray())
                {
                    item.WriteTo(writer);
                }
                writer.WriteStringValue(value);
                writer.WriteEndArray();
            }
            else
            {
                writer.WriteStartObject();
                if (args is { ValueKind: JsonValueKind.Object } given)
                {
                    foreach (var member in given.EnumerateObject())
                    {
                        if (!string.Equals(member.Name, Value, StringComparison.OrdinalIgnoreCase))
                        {
                            member.WriteTo(writer);
                        }
                    }
                }
                else if (args is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) } other)
                {
                    writer.WritePropertyName("args");
                    other.WriteTo(writer);
                }
                writer.WriteString(Value, value);
                writer.WriteEndObject();
            }
        }

        return JsonElement.Parse(buffer.WrittenSpan);
    }
}
