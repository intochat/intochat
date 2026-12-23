using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.Tasks;

public enum TaskStatus
{
    Queued = 0,

    InProgress = 1,

    NeedsYou = 2,

    Waiting = 3,

    Completed = 4,

    Failed = 5,
}

[GenerateSerializer, Alias("tasks.ask-prompt")]
public sealed record TaskAskPrompt(
    [property: Id(0)] string Question,
    [property: Id(1)] string[] Options,
    [property: Id(2)] int? RecommendedIndex = null);

[GenerateSerializer, Alias("tasks.ask-answer")]
public sealed record TaskAskAnswer(
    [property: Id(0)] int SelectedOptionIndex,
    [property: Id(1)] string SelectedOption,
    [property: Id(2)] string AnsweredBy,
    [property: Id(3)] DateTimeOffset AnsweredAt);

[GenerateSerializer, Alias("tasks.artifact-link")]
public sealed record TaskArtifactLink(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Label,
    [property: Id(2)] string Uri,
    [property: Id(3)] string? CommitSha = null);

[GenerateSerializer, Alias("tasks.record")]
public sealed record TaskRecord(
    [property: Id(0)] string TaskId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Description,
    [property: Id(3)] TaskStatus Status,
    [property: Id(4)] string Owner,
    [property: Id(5)] string Tag,
    [property: Id(6)] DateTimeOffset CreatedAt,
    [property: Id(7)] DateTimeOffset UpdatedAt,
    [property: Id(8)] string? FlowId = null,
    [property: Id(9)] string? ConversationId = null,
    [property: Id(10)] string? Summary = null,
    [property: Id(11)] TaskAskPrompt? PendingAsk = null,
    [property: Id(12)] TaskAskAnswer? LastAnswer = null,
    TaskArtifactLink[]? Artifacts = null,
    string[]? AllowedContracts = null)
{
    [Id(13)]
    public TaskArtifactLink[] Artifacts { get; init; } = Artifacts ?? [];

    [Id(14)]
    public string[] AllowedContracts { get; init; } = AllowedContracts ?? [];

    [Id(15)]
    public string? ConfirmationPlanId { get; init; }
}

[Signal("tasks.changed")]
public sealed record TasksChanged(string TaskId, TaskStatus Status) : Signal;

[Signal("tasks.asked")]
public sealed record TaskAsked(
    string TaskId,
    string Question,
    string[] Options,
    int? RecommendedIndex) : Signal;

[NeuronAlias("tasks"), DefaultNeuronType("tasks"), DefaultNeuronKey(DefaultKey)]
public interface ITasks
{
    const string DefaultKey = "tasks/board";

    static NeuronId Key(BrainId brain) => new(brain, "tasks", DefaultKey);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<TaskRecord[]> List(TaskStatus? status = null);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<TaskRecord?> Read(string taskId);
    Task<TaskRecord> Create(
        string title,
        string description = "",
        string tag = "Task",
        string? flowId = null,
        string[]? allowedContracts = null,
        string? conversationId = null);

    Task<TaskRecord> Transition(
        string taskId,
        TaskStatus status,
        string? summary = null);

    Task<TaskRecord> Ask(
        string taskId,
        TaskAskPrompt prompt);

    [IntoChat.Access.PersonOnly]
    Task<TaskRecord> AnswerAsk(
        string taskId,
        string selectedOption);

    Task<TaskRecord> LinkArtifact(
        string taskId,
        TaskArtifactLink link);

    Task<int> ClearCompleted();
}
