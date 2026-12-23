using IntoChat.Invocation;
using IntoChat.Jobs;
using IntoChat.Neurons;

namespace IntoChat.Modules.AI;

[Neuron("jobs.tracker")]
internal sealed partial class JobTrackerNeuron(IJobStore? store = null) : Neuron, IJobTracker
{
    private static readonly InMemoryJobStore FallbackStore = new();
    private readonly IJobStore _store = store ?? FallbackStore;

    static JobTrackerNeuron() => RuntimeProtocol.Register(JobJsonContext.Default);

    public async Task<Job> Start(string id, string owner, string title, int totalSteps = 1, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var job = new Job(id.Trim(), owner.Trim(), title.Trim(), JobStatus.Running, 0, Math.Max(1, totalSteps), Context.Time.GetUtcNow());
        await _store.UpsertAsync(Id.Brain, job, ct);
        await Publish(new JobUpdated(job));
        return job;
    }

    public Task<Job> Progress(string id, int doneSteps, string? summary = null, CancellationToken ct = default)
        => TransitionAsync(id, j => j with { Status = JobStatus.Running, DoneSteps = Math.Max(0, doneSteps), Summary = summary ?? j.Summary, Prompt = null }, ct);

    public Task<Job> WaitForInput(string id, string prompt, CancellationToken ct = default)
        => TransitionAsync(id, j => j with { Status = JobStatus.WaitingInput, Prompt = prompt }, ct);

    public Task<Job> Complete(string id, string? summary = null, CancellationToken ct = default)
        => TransitionAsync(id, j => j with { Status = JobStatus.Completed, DoneSteps = j.TotalSteps, Summary = summary ?? j.Summary, Prompt = null, FinishedAt = Context.Time.GetUtcNow() }, ct);

    public Task<Job> Fail(string id, string error, CancellationToken ct = default)
        => TransitionAsync(id, j => j with { Status = JobStatus.Failed, Error = error, Prompt = null, FinishedAt = Context.Time.GetUtcNow() }, ct);

    public async Task<Job?> ProvideInput(string id, string action, string? input = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var current = await _store.GetAsync(Id.Brain, id.Trim(), ct);
        if (current is null) { return null; }
        var cancel = action.Equals("cancel", StringComparison.OrdinalIgnoreCase);
        var next = current with
        {
            Status = cancel ? JobStatus.Cancelled : JobStatus.Running,
            Prompt = null,
            Summary = !cancel && !string.IsNullOrWhiteSpace(input) ? input.Trim() : current.Summary,
            Error = cancel ? (string.IsNullOrWhiteSpace(input) ? "Cancelled" : input.Trim()) : current.Error,
            FinishedAt = cancel ? Context.Time.GetUtcNow() : null,
        };
        await _store.UpsertAsync(Id.Brain, next, ct);
        await Publish(new JobUpdated(next));
        await Publish(new JobInputProvided(next.Id, action, input));
        return next;
    }

    public Task<Job?> Get(string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return _store.GetAsync(Id.Brain, id.Trim(), ct);
    }

    public Task<Job[]> List(bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return _store.ListAsync(Id.Brain, includeRecentTerminal, owner, ct);
    }

    private async Task<Job> TransitionAsync(string id, Func<Job, Job> transform, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var current = await _store.GetAsync(Id.Brain, id.Trim(), ct)
            ?? throw new InvalidOperationException($"Job '{id}' has not been started.");
        var next = transform(current);
        await _store.UpsertAsync(Id.Brain, next, ct);
        await Publish(new JobUpdated(next));
        return next;
    }
}
