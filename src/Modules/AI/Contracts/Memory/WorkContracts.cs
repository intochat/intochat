using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Memory;

public readonly record struct WorkId
{
    public string Value { get; }

    public WorkId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value.Trim();
    }

    public static bool TryParse(string? raw, out WorkId id)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            id = default;
            return false;
        }
        id = new WorkId(raw);
        return true;
    }

    public static WorkId From(string owner, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var bytes = Encoding.UTF8.GetBytes($"{owner.Trim()}|{key.Trim()}");
        return new WorkId(Convert.ToHexStringLower(SHA256.HashData(bytes))[..24]);
    }

    public static implicit operator string(WorkId id)
    {
        return id.Value;
    }

    public override string ToString() => Value ?? string.Empty;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(QueuedPhase), "queued")]
[JsonDerivedType(typeof(RunningPhase), "running")]
[JsonDerivedType(typeof(BlockedPhase), "blocked")]
[JsonDerivedType(typeof(CompletedPhase), "completed")]
[JsonDerivedType(typeof(FailedPhase), "failed")]
[JsonDerivedType(typeof(CancelledPhase), "cancelled")]
public abstract record WorkPhaseState
{
    private WorkPhaseState() { }

    [JsonIgnore] public abstract string PhaseName { get; }
    [JsonIgnore] public bool IsActive => this is RunningPhase or BlockedPhase;
    [JsonIgnore] public bool IsTerminal => this is CompletedPhase or FailedPhase or CancelledPhase;
    [JsonIgnore] public bool IsCompleted => this is CompletedPhase;
    [JsonIgnore] public bool IsFailed => this is FailedPhase;
    [JsonIgnore] public bool IsCancelled => this is CancelledPhase;

    [JsonIgnore]
    public long CurrentCursor => this switch
    {
        RunningPhase r => r.Cursor,
        BlockedPhase b => b.ResumeCursor,
        FailedPhase f => f.LastCursor,
        _ => 0L,
    };

    public int EffectiveDone(int total) => this switch
    {
        RunningPhase r => r.Done,
        BlockedPhase b => b.Done,
        CompletedPhase => total,
        _ => 0,
    };

    public sealed record QueuedPhase(DateTimeOffset QueuedAt) : WorkPhaseState
    {
        [JsonIgnore] public override string PhaseName => "queued";
    }

    public sealed record RunningPhase(string ActiveStep, int Done, int Total, long Cursor = 0) : WorkPhaseState
    {
        [JsonIgnore] public override string PhaseName => "running";
    }

    public sealed record BlockedPhase(WorkBlockReason Reason, DateTimeOffset BlockedAt, int Done, int Total, long ResumeCursor = 0) : WorkPhaseState
    {
        [JsonIgnore] public override string PhaseName => "blocked";
    }

    public sealed record CompletedPhase(string Summary, DateTimeOffset CompletedAt) : WorkPhaseState
    {
        [JsonIgnore] public override string PhaseName => "completed";
    }

    public sealed record FailedPhase(string Error, bool Retryable, long LastCursor, DateTimeOffset FailedAt) : WorkPhaseState
    {
        [JsonIgnore] public override string PhaseName => "failed";
    }

    public sealed record CancelledPhase(string CancelledBy, DateTimeOffset CancelledAt) : WorkPhaseState
    {
        [JsonIgnore] public override string PhaseName => "cancelled";
    }
}
