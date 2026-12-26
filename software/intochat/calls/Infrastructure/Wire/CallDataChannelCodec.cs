using IntoChat.Software.Calls.Infrastructure.Wire;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI.Media;

namespace IntoChat.Software.Calls.Infrastructure.Wire;

internal enum CallControlCommandKind
{
    Unknown,
    Interrupt,
    PushToAsk,
}

internal readonly record struct CallControlCommand(CallControlCommandKind Kind, bool Active = false);

internal static class CallDataChannelCodec
{
    public static bool TryDecodeControl(ReadOnlySpan<byte> data, out CallControlCommand command)
    {
        command = default;
        if (data.IsEmpty) { return false; }

        try
        {
            using var doc = JsonDocument.Parse(data.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("type", out var typeProp)
                || typeProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            return TryMapCommand(typeProp.GetString()?.Trim().ToLowerInvariant(), doc.RootElement, out command);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryMapCommand(string? type, JsonElement root, out CallControlCommand command)
    {
        switch (type)
        {
            case "interrupt":
                command = new CallControlCommand(CallControlCommandKind.Interrupt);
                return true;

            case "push_to_ask":
                var active = !root.TryGetProperty("active", out var activeProp) || activeProp.ValueKind != JsonValueKind.False;
                command = new CallControlCommand(CallControlCommandKind.PushToAsk, active);
                return true;

            default:
                command = default;
                return false;
        }
    }

    public static string EncodeStateJson(string state)
        => JsonSerializer.Serialize(new CallDataStateWire("state", state), PluginsMediaJsonContext.Default.CallDataStateWire);

    public static string EncodeStateJson(string state, int turnEpoch)
        => JsonSerializer.Serialize(new CallDataStateWire("state", state, turnEpoch), PluginsMediaJsonContext.Default.CallDataStateWire);

    public static string EncodeToolJson(string callId, string name, string status, string? label)
        => JsonSerializer.Serialize(new CallDataToolWire("tool", callId, name, status, label ?? name), PluginsMediaJsonContext.Default.CallDataToolWire);

    public static string EncodeErrorJson(string message)
        => JsonSerializer.Serialize(new CallDataErrorWire("error", message), PluginsMediaJsonContext.Default.CallDataErrorWire);

    public static string EncodeCapabilitiesJson(bool answer, bool captions, string? answerReason)
        => JsonSerializer.Serialize(new CallDataCapabilitiesWire("capabilities", answer, captions, answerReason), PluginsMediaJsonContext.Default.CallDataCapabilitiesWire);

    public static byte[] ToUtf8Bytes(string json) => Encoding.UTF8.GetBytes(json);
}
