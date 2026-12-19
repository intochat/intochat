using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps.Tasks;

[Neuron("tasks")]
internal sealed class TasksNeuron : Neuron<TasksNeuronState>, ITasks
{
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain)).ConfigureAwait(true);
    }

    public Task<TaskRecord[]> List(TaskStatus? status = null)
    {
        IEnumerable<TaskRecord> query = State.Tasks;
        if (status is { } s) { query = query.Where(t => t.Status == s); }
        return Task.FromResult(query.ToArray());
    }

    public Task<TaskRecord?> Read(string taskId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        var trimmed = taskId.Trim();
        return Task.FromResult(State.Tasks.FirstOrDefault(t => string.Equals(t.TaskId, trimmed, StringComparison.Ordinal)));
    }

    public async Task<TaskRecord> Create(
        string title,
        string description = "",
        string tag = "Task",
        string? flowId = null,
        string[]? allowedContracts = null,
        string? conversationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var (record, nextSequence) = TasksDomain.BuildRecord(
            State, Context.Caller, Context.Time.GetUtcNow(), title, description, tag, flowId, allowedContracts, conversationId);
        var next = State with { Tasks = [.. State.Tasks, record], Revision = State.Revision + 1, NextSequence = nextSequence };
        await Save(next, new TasksChanged(record.TaskId, record.Status)).ConfigureAwait(true);
        return record;
    }

    public async Task<TaskRecord> Transition(string taskId, TaskStatus status, string? summary = null)
    {
        var (index, current) = TasksDomain.FindTask(State.Tasks, taskId);
        if ((current.Status == TaskStatus.NeedsYou || current.PendingAsk is not null)
            && status is not (TaskStatus.NeedsYou or TaskStatus.Failed))
        {
            var caller = RequireSameBrain(() => new UnauthorizedAccessException("Only a signed-in person or the bound flow may exit NeedsYou."));
            if (!TasksDomain.CanExitNeedsYou(caller, Id.Brain, current))
            {
                throw new UnauthorizedAccessException("Cannot exit NeedsYou without a direct person answer (RequiresPerson = true).");
            }
        }

        var updated = current with
        {
            Status = status,
            Summary = summary is null ? current.Summary : summary.Trim(),
            PendingAsk = status == TaskStatus.NeedsYou ? current.PendingAsk : null,
            ConfirmationPlanId = status == TaskStatus.NeedsYou ? current.ConfirmationPlanId : null,
            UpdatedAt = Context.Time.GetUtcNow(),
        };
        await SaveTaskUpdate(index, updated).ConfigureAwait(true);
        return updated;
    }

    public async Task<TaskRecord> Ask(string taskId, TaskAskPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        TasksDomain.ValidatePrompt(prompt);
        var (index, current) = TasksDomain.FindTask(State.Tasks, taskId);
        var normalizedPrompt = new TaskAskPrompt(prompt.Question.Trim(), prompt.Options.Select(static o => o.Trim()).ToArray(), prompt.RecommendedIndex);
        var updated = current with { Status = TaskStatus.NeedsYou, PendingAsk = normalizedPrompt, UpdatedAt = Context.Time.GetUtcNow() };
        await Save(
            State with { Tasks = TasksDomain.ReplaceAt(State.Tasks, index, updated), Revision = State.Revision + 1 },
            [new TaskAsked(updated.TaskId, normalizedPrompt.Question, normalizedPrompt.Options, normalizedPrompt.RecommendedIndex), new TasksChanged(updated.TaskId, updated.Status)]).ConfigureAwait(true);
        return updated;
    }

    [On]
    public async Task OnConfirmationResolved(ConfirmationResolved resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        var index = Array.FindIndex(State.Tasks, t => t.PendingAsk is not null && string.Equals(t.ConfirmationPlanId, resolved.PlanId, StringComparison.Ordinal));
        if (index < 0) { return; }
        await SaveTaskUpdate(index, TasksDomain.ResolveConfirmation(State.Tasks[index], resolved)).ConfigureAwait(true);
    }

    public async Task<TaskRecord> AnswerAsk(string taskId, string selectedOption)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedOption);
        var caller = RequireSameBrain(() => new UnauthorizedAccessException("Only a signed-in person of this brain may answer a task question."));
        var answeredBy = TasksDomain.ResolvePersonAnswerer(caller, Id.Brain);
        var (index, current) = TasksDomain.FindTask(State.Tasks, taskId);
        if (current.PendingAsk is not { } pending)
        {
            throw new InvalidOperationException($"Task '{current.TaskId}' has no pending question to answer.");
        }

        var trimmedOption = selectedOption.Trim();
        var optionIndex = Array.FindIndex(pending.Options, o => string.Equals(o, trimmedOption, StringComparison.OrdinalIgnoreCase));
        if (optionIndex < 0)
        {
            throw new ArgumentException($"Option '{trimmedOption}' is not one of the choices for task '{current.TaskId}'.", nameof(selectedOption));
        }

        var answer = new TaskAskAnswer(optionIndex, pending.Options[optionIndex], answeredBy, Context.Time.GetUtcNow());
        var updated = current with { Status = TaskStatus.InProgress, PendingAsk = null, ConfirmationPlanId = null, LastAnswer = answer, UpdatedAt = answer.AnsweredAt };
        await SaveTaskUpdate(index, updated).ConfigureAwait(true);
        return updated;
    }

    public async Task<TaskRecord> LinkArtifact(string taskId, TaskArtifactLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentException.ThrowIfNullOrWhiteSpace(link.Kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(link.Label);
        ArgumentException.ThrowIfNullOrWhiteSpace(link.Uri);

        var (index, current) = TasksDomain.FindTask(State.Tasks, taskId);
        var normalized = new TaskArtifactLink(link.Kind.Trim(), link.Label.Trim(), link.Uri.Trim(), string.IsNullOrWhiteSpace(link.CommitSha) ? null : link.CommitSha.Trim());
        if (current.Artifacts.Any(a => string.Equals(a.Kind, normalized.Kind, StringComparison.Ordinal) && string.Equals(a.Uri, normalized.Uri, StringComparison.Ordinal)))
        {
            return current;
        }

        var updated = current with { Artifacts = [.. current.Artifacts, normalized], UpdatedAt = Context.Time.GetUtcNow() };
        await SaveTaskUpdate(index, updated).ConfigureAwait(true);
        return updated;
    }

    public async Task<int> ClearCompleted()
    {
        var remaining = State.Tasks.Where(static t => t.Status != TaskStatus.Completed).ToArray();
        var cleared = State.Tasks.Length - remaining.Length;
        if (cleared == 0) { return 0; }
        await Save(State with { Tasks = remaining, Revision = State.Revision + 1 }, new TasksChanged("*", TaskStatus.Completed)).ConfigureAwait(true);
        return cleared;
    }

    private Task SaveTaskUpdate(int index, TaskRecord updated)
        => Save(State with { Tasks = TasksDomain.ReplaceAt(State.Tasks, index, updated), Revision = State.Revision + 1 }, new TasksChanged(updated.TaskId, updated.Status));
}
