using DigitalBrain;
using System.Buffers;
using System.Text.Json;

namespace DigitalBrain.Capabilities.Tools;

public static class ToolAsks
{
    public static Ask Run(this Asks<ITool> tools, string tool, JsonElement args, string key, bool repeatable = false)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(key);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("tool"u8, tool);
            if (args.ValueKind == JsonValueKind.Undefined)
            {
                writer.WriteNull("args"u8);
            }
            else
            {
                writer.WritePropertyName("args"u8);
                args.WriteTo(writer);
            }

            writer.WriteEndObject();
            writer.Flush();
        }

        return tools.Call(nameof(ITool.Run), key, JsonElement.Parse(buffer.WrittenSpan)) with { Repeatable = repeatable };
    }
}
