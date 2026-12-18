using System.Buffers;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Mcp;

// A tool's text result as JSON: parsed when it is JSON, otherwise wrapped as {"result": text}.
internal static partial class ToolResultJson
{
    public static JsonElement From(string text, ILogger log)
    {
        if (LooksLikeJson(text))
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                Debug_Wrapping_non_JSON_tool_result_text(log);
            }
        }
        else
        {
            Debug_Wrapping_non_JSON_tool_result_text(log);
        }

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

    private static bool LooksLikeJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.AsSpan().Trim();
        if (trimmed.IsEmpty)
        {
            return false;
        }

        return trimmed[0] switch
        {
            '{' => trimmed[^1] == '}',
            '[' => trimmed[^1] == ']',
            '"' => trimmed.Length >= 2 && trimmed[^1] == '"',
            't' => trimmed.SequenceEqual("true"),
            'f' => trimmed.SequenceEqual("false"),
            'n' => trimmed.SequenceEqual("null"),
            '-' or >= '0' and <= '9' => double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _),
            _ => false,
        };
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Wrapping non-JSON tool result text.")]
    private static partial void Debug_Wrapping_non_JSON_tool_result_text(ILogger logger);
}
