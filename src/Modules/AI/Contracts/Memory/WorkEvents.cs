using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "reason")]
[JsonDerivedType(typeof(ApprovalBlock), "awaiting_approval")]
[JsonDerivedType(typeof(UserInputBlock), "awaiting_user_input")]
[JsonDerivedType(typeof(DependencyBlock), "awaiting_dependency")]
[JsonDerivedType(typeof(ExternalQuotaOrAuth), "external_quota_or_auth")]
public abstract record WorkBlockReason
{
    private WorkBlockReason() { }

    [JsonIgnore] public abstract string SummaryText { get; }

    public sealed record ApprovalBlock(string Prompt, string ActionDigest) : WorkBlockReason
    {
        [JsonIgnore] public override string SummaryText => Prompt;
    }

    public sealed record UserInputBlock(string Question, string[] Choices) : WorkBlockReason
    {
        [JsonIgnore] public override string SummaryText => Question;
    }

    public sealed record DependencyBlock(string[] UpstreamWorkIds) : WorkBlockReason
    {
        [JsonIgnore] public override string SummaryText => $"Waiting on: {string.Join(", ", UpstreamWorkIds)}";
    }

    public sealed record ExternalQuotaOrAuth(string Provider, string Diagnostic) : WorkBlockReason
    {
        [JsonIgnore] public override string SummaryText => $"{Provider}: {Diagnostic}";
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "eventType")]
[JsonDerivedType(typeof(Started), "work.started")]
[JsonDerivedType(typeof(Progressed), "work.progressed")]
[JsonDerivedType(typeof(Blocked), "work.blocked")]
[JsonDerivedType(typeof(Unblocked), "work.unblocked")]
[JsonDerivedType(typeof(CodeChanged), "work.code_changed")]
[JsonDerivedType(typeof(ArtifactProduced), "work.artifact")]
[JsonDerivedType(typeof(Finished), "work.finished")]
public abstract record WorkEvent(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp) : Signal
{
    private WorkEvent() : this("", "", "", default) { }

    [Signal("work.started")]
    public sealed record Started(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, string Title, int TotalSteps)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.progressed")]
    public sealed record Progressed(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, string StepDescription, int Done, int Total, long Cursor)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.blocked")]
    public sealed record Blocked(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, WorkBlockReason Reason)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.unblocked")]
    public sealed record Unblocked(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, string ResolutionPayload)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.code_changed")]
    public sealed record CodeChanged(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, string[] ChangedFiles, string Description, string? CommitSha = null)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.artifact")]
    public sealed record ArtifactProduced(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, string Key, string UriOrValue)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);

    [Signal("work.finished")]
    public sealed record Finished(string WorkId, string SourceId, string ConversationKey, DateTimeOffset Timestamp, WorkPhaseState TerminalPhase)
        : WorkEvent(WorkId, SourceId, ConversationKey, Timestamp);
}
