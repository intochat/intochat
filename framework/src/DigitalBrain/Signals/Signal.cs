using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace DigitalBrain;

public abstract record Signal;

public static class SignalTypes
{
    private static readonly ConcurrentDictionary<Type, string> Cache = new();

    public static void Register<TSignal>(string alias) where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        var type = typeof(TSignal);
        var existing = Cache.GetOrAdd(type, alias);
        if (!string.Equals(existing, alias, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Signal type '{type.Name}' is already registered as '{existing}' and cannot be re-registered as '{alias}'.");
        }
    }

    public static string Of<TSignal>() where TSignal : Signal => Resolve(typeof(TSignal));

    public static string Of(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Resolve(signal.GetType());
    }

    private static string Resolve(Type type)
        => Cache.GetOrAdd(type, static t => (t.FullName ?? t.Name).Replace('+', '.'));
}

public sealed record SignalEnvelope
{
    [JsonConstructor]
    public SignalEnvelope(
        string id,
        string traceId,
        string? parentId,
        DateTimeOffset occurredAt,
        NeuronId? publisher,
        Signal payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        ArgumentNullException.ThrowIfNull(payload);
        Id = id;
        TraceId = traceId;
        ParentId = parentId;
        OccurredAt = occurredAt;
        Publisher = publisher;
        Payload = payload;
    }

    public string Id { get; }

    public string TraceId { get; }

    public string? ParentId { get; }

    public DateTimeOffset OccurredAt { get; }

    public NeuronId? Publisher { get; }

    public Signal Payload { get; }

    [JsonIgnore]
    public string SignalType => SignalTypes.Of(Payload);
}

public sealed record StimulusOptions(
    string? TraceId = null,
    string? ParentId = null,
    NeuronId? Publisher = null,
    int? MaxHops = null,
    int? MaxFrontier = null);
