using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Tasks.Contracts;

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
    [property: Id(8)] string? Summary = null,
    [property: Id(9)] TaskAskPrompt? PendingAsk = null,
    [property: Id(10)] TaskAskAnswer? LastAnswer = null,
    StorageRef[]? Artifacts = null)
{
    [Id(11)]
    public StorageRef[] Artifacts { get; init; } = Artifacts ?? [];
}

[GenerateSerializer, Signal("tasks.changed")]
public sealed record TasksChanged(
    [property: Id(0)] string TaskId,
    [property: Id(1)] TaskStatus Status) : Signal;

[GenerateSerializer, Signal("tasks.asked")]
public sealed record TaskAsked(
    [property: Id(0)] string TaskId,
    [property: Id(1)] string Question,
    [property: Id(2)] string[] Options,
    [property: Id(3)] int? RecommendedIndex) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ITasks : INeuron
{
    const string TypeName = "tasks";
    const string DefaultKey = "tasks/board";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<TaskRecord[]> ListAsync(TaskStatus? status = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<TaskRecord?> ReadAsync(string taskId, CancellationToken ct = default);

    Task<TaskRecord> CreateAsync(
        string title,
        string description = "",
        string tag = "Task",
        CancellationToken ct = default);

    Task<TaskRecord> TransitionAsync(
        string taskId,
        TaskStatus status,
        string? summary = null,
        CancellationToken ct = default);

    Task<TaskRecord> AskAsync(
        string taskId,
        TaskAskPrompt prompt,
        CancellationToken ct = default);

    [PersonOnly]
    Task<TaskRecord> AnswerAskAsync(
        string taskId,
        string selectedOption,
        CancellationToken ct = default);

    Task<TaskRecord> AttachArtifactAsync(
        string taskId,
        StorageRef artifact,
        CancellationToken ct = default);

    Task<int> ClearCompletedAsync(CancellationToken ct = default);
}

[NeuronAlias("app.tasks"), DefaultNeuronType("app.tasks")]
public interface ITasksScreen : IScreen;
