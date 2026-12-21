using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain.Streams;

[JsonConverter(typeof(ParsableStringJsonConverter<SubscriptionId>))]
public readonly record struct SubscriptionId : IParsable<SubscriptionId>
{
    public SubscriptionId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException("SubscriptionId must be 1-160 printable characters.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }

    public static SubscriptionId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SubscriptionId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SubscriptionId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new SubscriptionId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsPrintable(value, 160);

    public override string ToString() => Value ?? string.Empty;
}

public readonly record struct StreamCursor : IComparable<StreamCursor>
{
    public static StreamCursor Start { get; } = new(0L);

    public StreamCursor(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        Sequence = sequence;
    }

    public long Sequence { get; }

    public static bool operator <(StreamCursor left, StreamCursor right) => left.Sequence < right.Sequence;
    public static bool operator <=(StreamCursor left, StreamCursor right) => left.Sequence <= right.Sequence;
    public static bool operator >(StreamCursor left, StreamCursor right) => left.Sequence > right.Sequence;
    public static bool operator >=(StreamCursor left, StreamCursor right) => left.Sequence >= right.Sequence;

    public int CompareTo(StreamCursor other) => Sequence.CompareTo(other.Sequence);

    public override string ToString() => Sequence.ToString(CultureInfo.InvariantCulture);
}

public readonly record struct SignalStreamTopic(BrainId Brain, SignalTypeId SignalType)
{
    public override string ToString() => $"{Brain.Value}:{SignalType.Value}";
}

public sealed record SequencedSignalEnvelope(StreamCursor Cursor, SignalEnvelope Envelope);

public interface ISignalStream : IAsyncDisposable
{
    ValueTask<StreamCursor> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        SubscriptionId? durableSubscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        CancellationToken ct = default);

    ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor cursor,
        CancellationToken ct = default);

    ValueTask<StreamCursor?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        CancellationToken ct = default);
}
