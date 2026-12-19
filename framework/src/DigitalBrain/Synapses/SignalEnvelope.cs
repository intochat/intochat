using System.Text.Json;

namespace DigitalBrain;

public sealed record SignalEnvelope(string Alias, JsonElement Payload, string? TraceId, string? CausationId);
