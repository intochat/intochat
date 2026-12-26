using System.Text.Json.Serialization;

namespace IntoChat.Capabilities.Storage;

public enum QuotaState
{
    Known,

    Unlimited,

    Unknown,
}

[GenerateSerializer, Immutable]
public sealed record Quota
{
    [JsonConstructor]
    public Quota(QuotaState State, long? Used, long? Total, bool Pooled = false)
    {
        switch (State)
        {
            case QuotaState.Known:
                if (Used is not { } used || Total is not { } total) { throw new ArgumentOutOfRangeException(nameof(Used), "A known quota needs used and total."); }
                ArgumentOutOfRangeException.ThrowIfNegative(used, nameof(Used));
                ArgumentOutOfRangeException.ThrowIfNegative(total, nameof(Total));
                ArgumentOutOfRangeException.ThrowIfGreaterThan(used, total, nameof(Used));
                break;
            case QuotaState.Unlimited:
                if (Total is not null) { throw new ArgumentOutOfRangeException(nameof(Total), "An unlimited quota has no total."); }
                if (Used is { } unlimitedUsed) { ArgumentOutOfRangeException.ThrowIfNegative(unlimitedUsed, nameof(Used)); }
                break;
            case QuotaState.Unknown:
                if (Used is not null || Total is not null) { throw new ArgumentOutOfRangeException(nameof(Used), "An unknown quota has no numbers."); }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(State));
        }
        this.State = State;
        this.Used = Used;
        this.Total = Total;
        this.Pooled = Pooled;
    }

    [Id(0)]
    public QuotaState State { get; }

    [Id(1)]
    public long? Used { get; }

    [Id(2)]
    public long? Total { get; }

    [Id(3)]
    public bool Pooled { get; }

    public static Quota Unknown { get; } = new(QuotaState.Unknown, null, null);

    public static Quota Known(long used, long total, bool pooled = false) => new(QuotaState.Known, used, total, pooled);

    public static Quota Unlimited(long? used) => new(QuotaState.Unlimited, used, null);
}
