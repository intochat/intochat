using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Tools.Work;

public static class OrchestrationPhases
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Blocked = "blocked";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    public static bool IsTerminal(string? phase) =>
        string.Equals(phase, Completed, StringComparison.OrdinalIgnoreCase)
        || string.Equals(phase, Failed, StringComparison.OrdinalIgnoreCase)
        || string.Equals(phase, Cancelled, StringComparison.OrdinalIgnoreCase);
}

public static class DelegationTiers
{
    public const int Subagent = 1;
    public const int BackgroundTask = 2;
    public const int Worker = 3;

    public static int Clamp(int tier) => tier switch
    {
        <= Subagent => Subagent,
        >= Worker => Worker,
        _ => BackgroundTask,
    };

    public static string Name(int tier) => Clamp(tier) switch
    {
        Subagent => "subagent",
        BackgroundTask => "background-task",
        _ => "worker",
    };
}

[Signal("orchestration.changed")]
[GenerateSerializer, Immutable, Alias("ai.orchestration-changed")]
public sealed record OrchestrationChangedSignal(
    [property: Id(0)] string RunId,
    [property: Id(1)] string Phase,
    [property: Id(2)] int DelegationTier,
    [property: Id(3)] string? Summary = null) : Signal;

[GenerateSerializer, Immutable, Alias("ai.orchestration-spawn-request")]
public sealed record OrchestrationSpawnRequest(
    [property: Id(0)] string Goal,
    [property: Id(1)] int DelegationTier = DelegationTiers.Subagent,
    [property: Id(2)] string? ParentRunId = null,
    [property: Id(3)] string? Model = null,
    [property: Id(4)] string[]? ToolSources = null,
    [property: Id(5)] string[]? Steps = null,
    [property: Id(6)] string? ConversationId = null,
    [property: Id(7)] string? AgentHandle = null);

[GenerateSerializer, Immutable, Alias("ai.orchestration-steer-request")]
public sealed record OrchestrationSteerRequest(
    [property: Id(0)] string Action,
    [property: Id(1)] string? Note = null,
    [property: Id(2)] int? DelegationTier = null);

[GenerateSerializer, Immutable, Alias("ai.orchestration-step")]
public sealed record OrchestrationStepDto(
    [property: Id(0)] int Index,
    [property: Id(1)] string Title,
    [property: Id(2)] string Phase,
    [property: Id(3)] string? Output = null,
    [property: Id(4)] DateTimeOffset? UpdatedAtUtc = null);

[GenerateSerializer, Immutable, Alias("ai.orchestration-run")]
public sealed record OrchestrationRunDto(
    [property: Id(0)] string RunId,
    [property: Id(1)] string Goal,
    [property: Id(2)] string Phase,
    [property: Id(3)] int DelegationTier,
    [property: Id(4)] string? ParentRunId,
    [property: Id(5)] string? Summary,
    [property: Id(6)] DateTimeOffset CreatedAtUtc,
    [property: Id(7)] DateTimeOffset UpdatedAtUtc,
    [property: Id(8)] OrchestrationStepDto[] Steps,
    [property: Id(9)] string? ConversationId = null,
    [property: Id(10)] string? AgentHandle = null);

[NeuronAlias("ai.orchestrator"), DefaultNeuronType("ai.orchestrator"), DefaultNeuronKey("index")]
public interface IOrchestrator : IGrainWithStringKey
{
    [Description("Spawn a durable orchestrated work run at the requested 3-tier delegation level.")]
    Task<OrchestrationRunDto> Spawn(OrchestrationSpawnRequest request, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    [Description("Fetch the latest durable snapshot of an orchestrated work run.")]
    Task<OrchestrationRunDto?> Get(string runId, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    [Description("List all non-terminal orchestrated work runs tracked by this orchestrator.")]
    Task<OrchestrationRunDto[]> Active(CancellationToken ct = default);

    [Description("Steer an active orchestrated work run (pause, resume, cancel, complete, reprioritize, append-step).")]
    Task<OrchestrationRunDto?> Steer(string runId, OrchestrationSteerRequest request, CancellationToken ct = default);

    [Description("Report an updated work run snapshot back to the orchestrator index.")]
    Task ReportState(OrchestrationRunDto snapshot, CancellationToken ct = default);
}

[NeuronAlias("ai.orchestration-run"), DefaultNeuronType("ai.orchestration-run")]
public interface IOrchestrationRun : IGrainWithStringKey
{
    Task<OrchestrationRunDto> StartAsync(OrchestrationSpawnRequest request, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<OrchestrationRunDto?> ReadAsync(CancellationToken ct = default);

    Task<OrchestrationRunDto?> SteerAsync(OrchestrationSteerRequest request, CancellationToken ct = default);

    Task<OrchestrationRunDto> CheckpointAsync(OrchestrationRunDto snapshot, string? serializedSessionJson = null, string? continuationTokenJson = null, CancellationToken ct = default);
}
