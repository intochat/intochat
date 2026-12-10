using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Closed C# Discriminated Union representing the lifecycle phase of a durable work item.
/// </summary>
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

    [JsonIgnore]
    public abstract string PhaseName { get; }

    public sealed record QueuedPhase(DateTimeOffset QueuedAt) : WorkPhaseState
    {
        [JsonIgnore]
        public override string PhaseName => "queued";
    }

    public sealed record RunningPhase(
        string ActiveStep,
        int Done,
        int Total,
        long Cursor = 0) : WorkPhaseState
    {
        [JsonIgnore]
        public override string PhaseName => "running";
    }

    public sealed record BlockedPhase(
        WorkBlockReason Reason,
        DateTimeOffset BlockedAt,
        int Done,
        int Total,
        long ResumeCursor = 0) : WorkPhaseState
    {
        [JsonIgnore]
        public override string PhaseName => "blocked";
    }

    public sealed record CompletedPhase(
        string Summary,
        DateTimeOffset CompletedAt) : WorkPhaseState
    {
        [JsonIgnore]
        public override string PhaseName => "completed";
    }

    public sealed record FailedPhase(
        string Error,
        bool Retryable,
        long LastCursor,
        DateTimeOffset FailedAt) : WorkPhaseState
    {
        [JsonIgnore]
        public override string PhaseName => "failed";
    }

    public sealed record CancelledPhase(
        string CancelledBy,
        DateTimeOffset CancelledAt) : WorkPhaseState
    {
        [JsonIgnore]
        public override string PhaseName => "cancelled";
    }
}

/// <summary>
/// Closed C# Discriminated Union describing why a work item is blocked and how to unblock it.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "reason")]
[JsonDerivedType(typeof(ApprovalBlock), "awaiting_approval")]
[JsonDerivedType(typeof(UserInputBlock), "awaiting_user_input")]
[JsonDerivedType(typeof(DependencyBlock), "awaiting_dependency")]
[JsonDerivedType(typeof(ExternalQuotaOrAuth), "external_quota_or_auth")]
public abstract record WorkBlockReason
{
    private WorkBlockReason() { }

    [JsonIgnore]
    public abstract string SummaryText { get; }

    public sealed record ApprovalBlock(
        string Prompt,
        string ActionDigest) : WorkBlockReason
    {
        [JsonIgnore]
        public override string SummaryText => Prompt;
    }

    public sealed record UserInputBlock(
        string Question,
        string[] Choices) : WorkBlockReason
    {
        [JsonIgnore]
        public override string SummaryText => Question;
    }

    public sealed record DependencyBlock(
        string[] UpstreamWorkIds) : WorkBlockReason
    {
        [JsonIgnore]
        public override string SummaryText => $"Waiting on: {string.Join(", ", UpstreamWorkIds)}";
    }

    public sealed record ExternalQuotaOrAuth(
        string Provider,
        string Diagnostic) : WorkBlockReason
    {
        [JsonIgnore]
        public override string SummaryText => $"{Provider}: {Diagnostic}";
    }
}

/// <summary>
/// Multi-agent &amp; C# skill synchronization contract (aligned with IAW <c>IEvent : IAgentMessage</c>).
/// </summary>
public interface IAgentMessage
{
    string WorkId { get; }
    string SourceId { get; }
    string ConversationKey { get; }
    DateTimeOffset Timestamp { get; }
}

/// <summary>
/// Closed C# Discriminated Union of events streamed over Orleans Streams (<c>work/{brainId}/{workId}</c> and <c>brain.code/{brainId}</c>).
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "eventType")]
[JsonDerivedType(typeof(Started), "work.started")]
[JsonDerivedType(typeof(Progressed), "work.progressed")]
[JsonDerivedType(typeof(Blocked), "work.blocked")]
[JsonDerivedType(typeof(Unblocked), "work.unblocked")]
[JsonDerivedType(typeof(CodeChanged), "work.code_changed")]
[JsonDerivedType(typeof(ArtifactProduced), "work.artifact")]
[JsonDerivedType(typeof(Finished), "work.finished")]
public abstract record WorkEvent(
    string WorkId,
    string SourceId,
    string ConversationKey,
    DateTimeOffset Timestamp) : Signal, IAgentMessage
{
    private WorkEvent() : this("", "", "", default) { }

    [Signal("work.started")]
    public sealed record Started(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        string Title,
        int TotalSteps)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.progressed")]
    public sealed record Progressed(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        string StepDescription,
        int Done,
        int Total,
        long Cursor)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.blocked")]
    public sealed record Blocked(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        WorkBlockReason Reason)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.unblocked")]
    public sealed record Unblocked(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        string ResolutionPayload)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.code_changed")]
    public sealed record CodeChanged(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        string[] ChangedFiles,
        string Description,
        string? CommitSha = null)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.artifact")]
    public sealed record ArtifactProduced(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        string Key,
        string UriOrValue)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.finished")]
    public sealed record Finished(
        string WorkId,
        string SourceId,
        string ConversationKey,
        DateTimeOffset Timestamp,
        WorkPhaseState TerminalPhase)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);
}
