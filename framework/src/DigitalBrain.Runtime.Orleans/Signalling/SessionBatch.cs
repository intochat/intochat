using System.Text.Json;

namespace DigitalBrain.Runtime.Orleans.Signalling;

public sealed record SessionBatch(long Number, IReadOnlyList<SessionSignal> Signals);

public sealed record SessionSignal(string Source, long Sequence, string Alias, JsonElement Payload, DateTimeOffset At,
    string? TraceId = null, string? CausationId = null);

public sealed class SessionLimitException : InvalidOperationException
{
    public SessionLimitException() : base("The session holds the most synapses it may.") { }

    public SessionLimitException(string message) : base(message) { }

    public SessionLimitException(string message, Exception innerException) : base(message, innerException) { }
}
