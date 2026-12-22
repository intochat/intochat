using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DigitalBrain;

namespace IntoChat.OS.Modules.AI;

public readonly record struct OrchestrationId
{
    public string Value { get; }

    public OrchestrationId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value.Trim();
    }

    public static bool TryParse(string? raw, out OrchestrationId id)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            id = default;
            return false;
        }
        id = new OrchestrationId(raw);
        return true;
    }

    public static OrchestrationId From(string owner, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var bytes = Encoding.UTF8.GetBytes($"{owner.Trim()}|{key.Trim()}");
        return new OrchestrationId(Convert.ToHexStringLower(SHA256.HashData(bytes))[..24]);
    }

    public static implicit operator string(OrchestrationId id)
    {
        return id.Value;
    }

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(JsonStringEnumConverter<TaskPhase>))]
public enum TaskPhase
{
    [JsonStringEnumMemberName("queued")] Queued = 0,
    [JsonStringEnumMemberName("running")] Running = 1,
    [JsonStringEnumMemberName("blocked")] Blocked = 2,
    [JsonStringEnumMemberName("paused")] Paused = 3,
    [JsonStringEnumMemberName("completed")] Completed = 4,
    [JsonStringEnumMemberName("failed")] Failed = 5,
    [JsonStringEnumMemberName("cancelled")] Cancelled = 6,
}

[JsonConverter(typeof(JsonStringEnumConverter<SteerAction>))]
public enum SteerAction
{
    [JsonStringEnumMemberName("pause")] Pause = 0,
    [JsonStringEnumMemberName("resume")] Resume = 1,
    [JsonStringEnumMemberName("unblock")] Unblock = 2,
    [JsonStringEnumMemberName("prioritize")] Prioritize = 3,
    [JsonStringEnumMemberName("cancel")] Cancel = 4,
}

[GenerateSerializer, Alias("ai.orchestration.task-spec")]
public sealed record OrchestrationTaskSpec(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string Role = "worker",
    [property: Id(3)] string[]? DependsOn = null,
    [property: Id(4)] string[]? OwnedPaths = null,
    [property: Id(5)] bool IsolatedWorktree = false,
    [property: Id(6)] int TotalSteps = 1,
    [property: Id(7)] string Model = "gemini-4-neon-low");

[GenerateSerializer, Alias("ai.orchestration.task")]
public sealed record OrchestrationTask(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string Role,
    [property: Id(3)] TaskPhase Phase,
    [property: Id(4)] int DoneSteps,
    [property: Id(5)] int TotalSteps,
    [property: Id(6)] string Model,
    [property: Id(7)] string[] DependsOn,
    [property: Id(8)] string[] OwnedPaths,
    [property: Id(9)] string? WorktreeId = null,
    [property: Id(10)] string? CauseId = null,
    [property: Id(11)] string? Summary = null,
    [property: Id(12)] string? Question = null,
    [property: Id(13)] string? Error = null,
    [property: Id(14)] DateTimeOffset? StartedAt = null,
    [property: Id(15)] DateTimeOffset? FinishedAt = null)
{
    [JsonIgnore] public bool IsActive => Phase is TaskPhase.Queued or TaskPhase.Running or TaskPhase.Blocked or TaskPhase.Paused;
    [JsonIgnore] public bool IsBlocked => Phase == TaskPhase.Blocked;
    [JsonIgnore] public bool IsCompleted => Phase == TaskPhase.Completed;
    [JsonIgnore] public bool IsCancelled => Phase == TaskPhase.Cancelled;
    [JsonIgnore] public bool IsTerminal => Phase is TaskPhase.Completed or TaskPhase.Failed or TaskPhase.Cancelled;
}

[GenerateSerializer, Alias("ai.orchestration")]
public sealed record Orchestration(
    [property: Id(0)] string Id,
    [property: Id(1)] string Owner,
    [property: Id(2)] string Key,
    [property: Id(3)] string Title,
    [property: Id(4)] string ConversationKey,
    [property: Id(5)] TaskPhase Phase,
    [property: Id(6)] OrchestrationTask[] Tasks,
    [property: Id(7)] DateTimeOffset StartedAt,
    [property: Id(8)] string? ParentId = null,
    [property: Id(9)] int Priority = 0,
    [property: Id(10)] string? Error = null,
    [property: Id(11)] DateTimeOffset? FinishedAt = null)
{
    [JsonIgnore] public int DoneTasks => Tasks.Count(static t => t.Phase == TaskPhase.Completed);
    [JsonIgnore] public int TotalTasks => Tasks.Length;
    [JsonIgnore] public int DoneSteps => Tasks.Sum(static t => t.DoneSteps);
    [JsonIgnore] public int TotalSteps => Tasks.Sum(static t => Math.Max(1, t.TotalSteps));
    [JsonIgnore] public string? BlockedQuestion => Tasks.FirstOrDefault(static t => t.Phase == TaskPhase.Blocked)?.Question;
    [JsonIgnore] public bool IsActive => Phase is TaskPhase.Queued or TaskPhase.Running or TaskPhase.Blocked or TaskPhase.Paused;
    [JsonIgnore] public bool IsCompleted => Phase == TaskPhase.Completed;
    [JsonIgnore] public bool IsCancelled => Phase == TaskPhase.Cancelled;
    [JsonIgnore] public bool IsTerminal => Phase is TaskPhase.Completed or TaskPhase.Failed or TaskPhase.Cancelled;
}
