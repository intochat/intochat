using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI;

[GenerateSerializer, Alias("ai.orchestration.task-patch")]
public sealed record OrchestrationTaskPatch(
    [property: Id(0)] string TaskId,
    [property: Id(1)] TaskPhase Phase,
    [property: Id(2)] int? DoneSteps = null,
    [property: Id(3)] string? Summary = null,
    [property: Id(4)] string? CauseId = null,
    [property: Id(5)] string? WorktreeId = null,
    [property: Id(6)] string? Question = null,
    [property: Id(7)] string? Error = null);

[GenerateSerializer, Alias("ai.orchestration.steer")]
public sealed record OrchestrationSteer(
    [property: Id(0)] SteerAction Action,
    [property: Id(1)] string? TaskId = null,
    [property: Id(2)] string? Input = null,
    [property: Id(3)] int? Priority = null);

[Signal("orchestration.changed")]
public sealed record OrchestrationChanged(Orchestration Orchestration) : Signal;

[Signal("orchestration.steered")]
public sealed record OrchestrationSteered(string OrchestrationId, OrchestrationSteer Steer) : Signal;

[Signal("orchestration.code-changed")]
public sealed record OrchestrationCodeChanged(
    string OrchestrationId,
    string SourceId,
    string ConversationKey,
    DateTimeOffset Timestamp,
    string[] ChangedFiles,
    string Description,
    string? CommitSha = null) : Signal;

[NeuronAlias("ai.orchestrator"), DefaultNeuronType("ai.orchestrator"), DefaultNeuronKey(IndexKey)]
public interface IOrchestrator
{
    const string IndexKey = "index";
    const string MainTaskId = "main";

    Task<Orchestration> Start(
        string owner,
        string key,
        string title,
        string conversationKey,
        OrchestrationTaskSpec[]? tasks = null,
        string? parentId = null,
        CancellationToken ct = default);

    Task<Orchestration> UpdateTask(OrchestrationTaskPatch patch, CancellationToken ct = default);

    Task<Orchestration> Steer(OrchestrationSteer steer, CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave]
    Task RecordIndex(Orchestration orchestration, CancellationToken ct = default) => Task.CompletedTask;

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<Orchestration?> Inspect(string? orchestrationId = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<Orchestration[]> Active(bool includeRecentTerminal = false, CancellationToken ct = default);
}
