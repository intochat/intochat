using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Units;

namespace DigitalBrain.Runtime.Orleans;

public sealed class JournalPayloadException : IOException
{
    public JournalPayloadException(string message) : base(message) { }
    public JournalPayloadException(string message, Exception inner) : base(message, inner) { }
    public JournalPayloadException() { }
}

internal sealed class JournalPayloads(SignalTypeMap types)
{
    public SignalTypeMap Types { get; } = types;

    public static byte[] EncodeState<T>(T value)
    {
        try { return RuntimeProtocol.SerializeToUtf8Bytes(value, value?.GetType() ?? typeof(T)); }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        { throw new JournalPayloadException($"State {typeof(T).FullName} cannot be written as JSON.", error); }
    }

    public static T? DecodeState<T>(byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try { return (T?)RuntimeProtocol.Deserialize(json, typeof(T)); }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        { throw new JournalPayloadException($"Stored state is not a valid {typeof(T).FullName}.", error); }
    }

    public JournaledSignalPayload EncodeSignal(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal is EmittedSignal emitted) { return new JournaledSignalPayload(emitted.Alias, RuntimeProtocol.SerializeToUtf8Bytes(emitted.Payload, typeof(JsonElement))); }
        var type = signal.GetType();
        if (!Types.TryAliasOf(type, out var alias))
        { throw new JournalPayloadException($"Signal {type.FullName} has no registered [Signal] alias; register its assembly with AddJournalPayloads."); }
        try { return new JournaledSignalPayload(alias, RuntimeProtocol.SerializeToUtf8Bytes(signal, type)); }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        { throw new JournalPayloadException($"Signal {alias} cannot be written as JSON.", error); }
    }

    public Signal DecodeSignal(JournaledSignalPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!Types.TryResolve(payload.Type, out var type))
        { throw new JournalPayloadException($"Journaled signal '{payload.Type}' is not a registered [Signal] alias."); }
        try
        {
            return RuntimeProtocol.Deserialize(payload.Json, type) as Signal
                ?? throw new JournalPayloadException($"Journaled signal '{payload.Type}' is null.");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        { throw new JournalPayloadException($"Journaled signal '{payload.Type}' is not valid JSON for {type.FullName}.", error); }
    }
}
