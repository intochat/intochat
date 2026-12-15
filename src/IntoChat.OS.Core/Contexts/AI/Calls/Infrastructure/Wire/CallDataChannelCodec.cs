using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal enum CallControlCommandKind
{
    Unknown,
    Interrupt,
    PushToAsk,
}

internal readonly record struct CallControlCommand(CallControlCommandKind Kind, bool Active = false);

/// <summary>
/// Pure JSON wire codec for LiveKit call DataChannel packets (<c>{agent}.call.events</c> and <c>{agent}.call.control</c>).
/// Zero LiveKit SDK or AI provider dependencies.
/// </summary>
internal static class CallDataChannelCodec
{
    public static bool TryDecodeControl(ReadOnlySpan<byte> data, out CallControlCommand command)
    {
        command = default;
        if (data.IsEmpty)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(data.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("type", out var typeProp)
                || typeProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var type = typeProp.GetString()?.Trim().ToLowerInvariant();
            switch (type)
            {
                case "interrupt":
                    command = new CallControlCommand(CallControlCommandKind.Interrupt);
                    return true;

                case "push_to_ask":
                    var active = !doc.RootElement.TryGetProperty("active", out var activeProp)
                        || activeProp.ValueKind != JsonValueKind.False;
                    command = new CallControlCommand(CallControlCommandKind.PushToAsk, active);
                    return true;

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string EncodeStateJson(string state)
        => JsonSerializer.Serialize(new CallDataStateWire("state", state), AiModulePascalJsonContext.Default.CallDataStateWire);

    public static string EncodeToolJson(string callId, string name, string status, string? label)
        => JsonSerializer.Serialize(new CallDataToolWire("tool", callId, name, status, label ?? name), AiModulePascalJsonContext.Default.CallDataToolWire);

    public static string EncodeErrorJson(string message)
        => JsonSerializer.Serialize(new CallDataErrorWire("error", message), AiModulePascalJsonContext.Default.CallDataErrorWire);

    /// <summary>What this room can do, so the UI never offers Ask when nothing answers.</summary>
    public static string EncodeCapabilitiesJson(bool answer, bool captions, string? answerReason)
        => JsonSerializer.Serialize(new CallDataCapabilitiesWire("capabilities", answer, captions, answerReason), AiModulePascalJsonContext.Default.CallDataCapabilitiesWire);

    public static byte[] ToUtf8Bytes(string json) => Encoding.UTF8.GetBytes(json);
}
