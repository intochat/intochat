using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Calls.Application;

public sealed record InoCursorPacket(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("nx")] double Nx,
    [property: JsonPropertyName("ny")] double Ny,
    [property: JsonPropertyName("actionId")] string? ActionId = null,
    [property: JsonPropertyName("label")] string? Label = null);

public sealed record InoActionDecisionPacket(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("actionId")] string ActionId,
    [property: JsonPropertyName("approved")] bool Approved);

[JsonSerializable(typeof(InoCursorPacket))]
[JsonSerializable(typeof(InoActionDecisionPacket))]
internal sealed partial class InoCursorJsonContext : JsonSerializerContext;

public static class InoCursorProtocol
{
    public const string CollabTopic = "intochat.collab";

    public static byte[] EncodeCursor(double nx, double ny)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new InoCursorPacket("cursor", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0)),
            InoCursorJsonContext.Default.InoCursorPacket));

    public static byte[] EncodePing(double nx, double ny)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new InoCursorPacket("ping", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0)),
            InoCursorJsonContext.Default.InoCursorPacket));

    public static byte[] EncodeActionProposal(string actionId, string label, double nx, double ny)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new InoCursorPacket("ino_action_proposal", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0), actionId, label),
            InoCursorJsonContext.Default.InoCursorPacket));

    public static InoActionDecisionPacket? TryDecodeDecision(ReadOnlySpan<byte> payload)
    {
        try
        {
            var packet = JsonSerializer.Deserialize(payload, InoCursorJsonContext.Default.InoActionDecisionPacket);
            return packet is not null && string.Equals(packet.Type, "ino_action_decision", StringComparison.Ordinal)
                ? packet
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
