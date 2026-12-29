using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Storage;
using IntoChat.Software.Tasks.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;
using TaskStatus = IntoChat.Software.Tasks.Contracts.TaskStatus;

namespace IntoChat.Software.Tasks.Internal;

[GenerateSerializer, Alias("intochat.tasks.ledger-state")]
internal sealed record TaskLedgerState
{
    [Id(0)] public TaskRecord[] Tasks { get; init; } = [];
    [Id(1)] public int Sequence { get; init; }

    public (TaskLedgerState Next, TaskRecord Created) Create(
        string title,
        string description,
        string tag,
        string owner,
        DateTimeOffset now,
        int maxTasks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var nextSeq = Sequence + 1;
        var record = new TaskRecord(
            TaskId: $"task-{nextSeq:D4}",
            Title: title.Trim(),
            Description: description ?? string.Empty,
            Status: TaskStatus.Queued,
            Owner: owner,
            Tag: string.IsNullOrWhiteSpace(tag) ? "Task" : tag.Trim(),
            CreatedAt: now,
            UpdatedAt: now);

        var nextTasks = Tasks.Length >= maxTasks
            ? [.. Tasks.AsSpan(Tasks.Length - maxTasks + 1), record]
            : (TaskRecord[])[.. Tasks, record];

        return (this with { Tasks = nextTasks, Sequence = nextSeq }, record);
    }

    public (TaskLedgerState Next, TaskRecord Updated) Update(string taskId, Func<TaskRecord, TaskRecord> transform)
    {
        var index = Array.FindIndex(Tasks, t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Task '{taskId}' was not found.");
        }

        var updated = transform(Tasks[index]);
        var copy = (TaskRecord[])Tasks.Clone();
        copy[index] = updated;
        return (this with { Tasks = copy }, updated);
    }

    public (TaskLedgerState Next, TaskRecord Updated) AnswerAsk(
        string taskId,
        string selectedOption,
        string answeredBy,
        DateTimeOffset now)
    {
        return Update(taskId, task =>
        {
            if (task.PendingAsk is null)
            {
                throw new InvalidOperationException($"Task '{taskId}' has no pending ask prompt.");
            }

            var optionIndex = Array.FindIndex(
                task.PendingAsk.Options,
                o => string.Equals(o, selectedOption, StringComparison.OrdinalIgnoreCase));
            if (optionIndex < 0)
            {
                throw new ArgumentException($"Option '{selectedOption}' is not a valid choice for task '{taskId}'.", nameof(selectedOption));
            }

            var canonical = task.PendingAsk.Options[optionIndex];
            var answer = new TaskAskAnswer(optionIndex, canonical, answeredBy, now);
            return task with
            {
                PendingAsk = null,
                LastAnswer = answer,
                Status = TaskStatus.InProgress,
                UpdatedAt = now,
            };
        });
    }
}

[GrainType(ITasks.TypeName)]
internal sealed class TaskLedger(
    [PersistentState("tasks-ledger", "brain-state")] IPersistentState<TaskLedgerState> state,
    IOptions<TasksOptions> options,
    TimeProvider clock) : Neuron<TaskLedgerState>(state), ITasks
{
    protected override async Task Save(TaskLedgerState next, IReadOnlyList<Signal> signals)
    {
        await base.Save(next, signals);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            for (var i = 0; i < signals.Count; i++)
            {
                await sink.PublishAsync(Id, signals[i], ephemeral: false);
            }
        }
    }

    public Task<TaskRecord[]> ListAsync(TaskStatus? status = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var items = status is null
            ? State.Tasks
            : State.Tasks.Where(t => t.Status == status.Value).ToArray();
        return Task.FromResult(items);
    }

    public Task<TaskRecord?> ReadAsync(string taskId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var item = State.Tasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal));
        return Task.FromResult(item);
    }

    public async Task<TaskRecord> CreateAsync(
        string title,
        string description = "",
        string tag = "Task",
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var owner = ResolveCaller()?.For?.Account ?? Id.Brain.Value;
        var (nextState, created) = State.Create(
            title,
            description,
            tag,
            owner,
            clock.GetUtcNow(),
            options.Value.MaxTasksPerBoard);
        await Save(nextState, new TasksChanged(created.TaskId, created.Status));
        IntoChatTelemetry.TasksCreated.Add(1, new KeyValuePair<string, object?>("tag", created.Tag));
        return created;
    }

    public async Task<TaskRecord> TransitionAsync(
        string taskId,
        TaskStatus status,
        string? summary = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        var (nextState, updated) = State.Update(taskId, task => task with
        {
            Status = status,
            Summary = summary ?? task.Summary,
            UpdatedAt = now,
        });
        await Save(nextState, new TasksChanged(updated.TaskId, updated.Status));
        return updated;
    }

    public async Task<TaskRecord> AskAsync(
        string taskId,
        TaskAskPrompt prompt,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(prompt);
        var now = clock.GetUtcNow();
        var (nextState, updated) = State.Update(taskId, task => task with
        {
            PendingAsk = prompt,
            Status = TaskStatus.NeedsYou,
            UpdatedAt = now,
        });
        await Save(
            nextState,
            new TaskAsked(updated.TaskId, prompt.Question, prompt.Options, prompt.RecommendedIndex),
            new TasksChanged(updated.TaskId, updated.Status));
        return updated;
    }

    public async Task<TaskRecord> AnswerAskAsync(
        string taskId,
        string selectedOption,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var caller = ResolveCaller()
            ?? throw new UnauthorizedAccessException($"{Id}: call carries no authenticated caller.");
        if (!caller.CanInvokePersonOnly(Id.Brain))
        {
            throw new UnauthorizedAccessException("Answering a task ask prompt requires PersonOnly authority.");
        }

        var (nextState, updated) = State.AnswerAsk(
            taskId,
            selectedOption,
            caller.For?.Account ?? Id.Brain.Value,
            clock.GetUtcNow());
        await Save(nextState, new TasksChanged(taskId, updated.Status));
        return updated;
    }

    private Caller? ResolveCaller()
    {
        if (this.CurrentCaller() is { } ambient)
        {
            return ambient;
        }

        if (RequestContext.Get("db.test.caller") is string encoded)
        {
            var parts = encoded.Split(':', 3);
            if (parts.Length == 3 && string.Equals(parts[0], "person", StringComparison.Ordinal))
            {
                return Caller.OfPerson(new BrainId(parts[1]), parts[2]);
            }

            if (parts.Length == 3 && string.Equals(parts[0], "agent", StringComparison.Ordinal))
            {
                var brain = new BrainId(parts[1]);
                return Caller.OfPerson(brain, parts[2]).AsReaction();
            }
        }

        return null;
    }

    public async Task<TaskRecord> AttachArtifactAsync(
        string taskId,
        StorageRef artifact,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(artifact);
        var now = clock.GetUtcNow();
        var (nextState, updated) = State.Update(taskId, task => task with
        {
            Artifacts = [.. task.Artifacts, artifact],
            UpdatedAt = now,
        });
        await Save(nextState, new TasksChanged(updated.TaskId, updated.Status));
        return updated;
    }

    public async Task<int> ClearCompletedAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var remaining = State.Tasks.Where(t => t.Status != TaskStatus.Completed).ToArray();
        var removed = State.Tasks.Length - remaining.Length;
        if (removed > 0)
        {
            await Save(State with { Tasks = remaining }, Array.Empty<Signal>());
        }

        return removed;
    }
}
