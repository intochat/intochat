using System.Text.Json;

namespace IntoChat.OS;

public sealed record SignalEnvelope(string Alias, JsonElement Payload, string? TraceId, string? CausationId);
