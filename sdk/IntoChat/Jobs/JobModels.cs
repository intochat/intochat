using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Jobs;

public readonly record struct JobId
{
    public string Value { get; }

    public JobId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value.Trim();
    }

    public static JobId From(string owner, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var bytes = Encoding.UTF8.GetBytes($"{owner.Trim()}|{key.Trim()}");
        return new JobId(Convert.ToHexStringLower(SHA256.HashData(bytes))[..24]);
    }

    public static implicit operator string(JobId id) => id.Value;

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(JsonStringEnumConverter<JobStatus>))]
public enum JobStatus
{
    [JsonStringEnumMemberName("running")] Running = 0,
    [JsonStringEnumMemberName("waiting_input")] WaitingInput = 1,
    [JsonStringEnumMemberName("completed")] Completed = 2,
    [JsonStringEnumMemberName("failed")] Failed = 3,
    [JsonStringEnumMemberName("cancelled")] Cancelled = 4,
}

[GenerateSerializer, Alias("jobs.job")]
public sealed record Job(
    [property: Id(0)] string Id,
    [property: Id(1)] string Owner,
    [property: Id(2)] string Title,
    [property: Id(3)] JobStatus Status,
    [property: Id(4)] int DoneSteps,
    [property: Id(5)] int TotalSteps,
    [property: Id(6)] DateTimeOffset StartedAt,
    [property: Id(7)] string? Summary = null,
    [property: Id(8)] string? Prompt = null,
    [property: Id(9)] string? Error = null,
    [property: Id(10)] DateTimeOffset? FinishedAt = null)
{
    [JsonIgnore] public bool IsActive => Status is JobStatus.Running or JobStatus.WaitingInput;
    [JsonIgnore] public bool IsWaitingInput => Status == JobStatus.WaitingInput;
    [JsonIgnore] public bool IsCompleted => Status == JobStatus.Completed;
    [JsonIgnore] public bool IsCancelled => Status == JobStatus.Cancelled;
    [JsonIgnore] public bool IsTerminal => Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;
}

[Signal("job.updated")]
public sealed record JobUpdated(Job Job) : Signal;

[Signal("job.input")]
public sealed record JobInputProvided(string JobId, string Action, string? Input = null) : Signal;

public interface IJobStore
{
    Task UpsertAsync(BrainId brain, Job job, CancellationToken ct = default);
    Task<Job?> GetAsync(BrainId brain, string id, CancellationToken ct = default);
    Task<Job[]> ListAsync(BrainId brain, bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default);
}

public sealed class InMemoryJobStore : IJobStore
{
    private readonly ConcurrentDictionary<(string Brain, string Id), Job> _jobs = new();

    public Task UpsertAsync(BrainId brain, Job job, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _jobs[(brain.Value, job.Id)] = job;
        return Task.CompletedTask;
    }

    public Task<Job?> GetAsync(BrainId brain, string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_jobs.TryGetValue((brain.Value, id), out var job) ? job : null);
    }

    public Task<Job[]> ListAsync(BrainId brain, bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var query = _jobs
            .Where(kv => string.Equals(kv.Key.Brain, brain.Value, StringComparison.Ordinal))
            .Select(static kv => kv.Value);
        if (!includeRecentTerminal) { query = query.Where(static j => j.IsActive); }
        if (!string.IsNullOrWhiteSpace(owner))
        {
            var filter = owner.Trim();
            query = query.Where(j => j.Owner.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        return Task.FromResult(query.OrderByDescending(static j => j.StartedAt).Take(64).ToArray());
    }
}

[NeuronAlias("jobs.tracker"), DefaultNeuronType("jobs.tracker"), DefaultNeuronKey(DefaultKey)]
public interface IJobTracker
{
    const string DefaultKey = "default";

    Task<Job> Start(string id, string owner, string title, int totalSteps = 1, CancellationToken ct = default);
    Task<Job> Progress(string id, int doneSteps, string? summary = null, CancellationToken ct = default);
    Task<Job> WaitForInput(string id, string prompt, CancellationToken ct = default);
    Task<Job> Complete(string id, string? summary = null, CancellationToken ct = default);
    Task<Job> Fail(string id, string error, CancellationToken ct = default);
    Task<Job?> ProvideInput(string id, string action, string? input = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<Job?> Get(string id, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<Job[]> List(bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default);
}
