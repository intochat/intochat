using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI;

[Signal("orchestration.code-changed")]
public sealed record OrchestrationCodeChanged(
    string OrchestrationId,
    string SourceId,
    string ConversationKey,
    DateTimeOffset Timestamp,
    string[] ChangedFiles,
    string Description,
    string? CommitSha = null) : Signal;
