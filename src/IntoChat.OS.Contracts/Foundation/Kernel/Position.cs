namespace DigitalBrain.Kernel;

internal enum StateChange
{
    Write = 0,
    Clear = 1
}

internal readonly record struct Stamp(string? TraceId, string? CausationId);

internal readonly record struct Position(long Value) : IComparable<Position>
{
    public int CompareTo(Position other) => Value.CompareTo(other.Value);
    public static bool operator <(Position left, Position right) => left.Value < right.Value;
    public static bool operator >(Position left, Position right) => left.Value > right.Value;
    public static bool operator <=(Position left, Position right) => left.Value <= right.Value;
    public static bool operator >=(Position left, Position right) => left.Value >= right.Value;
    public static Position Zero => new(0);

    public static implicit operator Position(long value) { return new(value); }
    public static implicit operator long(Position position) { return position.Value; }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed record StateWrite(string Name, StateChange Change, ReadOnlyMemory<byte> Json, long? Expected)
{
    public RecordWrite ToRecord() => new(Name, Change, Json, Expected);
}

internal sealed record CursorMove(string Name, ReadOnlyMemory<byte> Json, long? Expected)
{
    public RecordWrite ToRecord() => new(Name, StateChange.Write, Json, Expected);
}
