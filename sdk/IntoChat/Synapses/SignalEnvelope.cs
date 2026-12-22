using System.Text.Json;

namespace IntoChat;

public sealed record SignalEnvelope(string Alias, JsonElement Payload, string? TraceId, string? CausationId);
