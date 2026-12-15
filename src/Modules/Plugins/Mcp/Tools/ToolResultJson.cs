using System.Buffers;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Mcp;

// A tool's text result as JSON: parsed when it is JSON, otherwise wrapped as {"result": text}.
internal static partial class ToolResultJson
{
    public static JsonElement From(string text, ILogger log)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException error)
        {
            Warn_Wrapping_non_JSON_tool_result_text(log, error);
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("result", text);
                writer.WriteEndObject();
            }
            using var wrapped = JsonDocument.Parse(buffer.WrittenMemory);
            return wrapped.RootElement.Clone();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Wrapping non-JSON tool result text.")]
    private static partial void Warn_Wrapping_non_JSON_tool_result_text(ILogger logger, Exception exception);
}
