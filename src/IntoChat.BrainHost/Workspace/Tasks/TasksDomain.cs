using System.Globalization;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Confirmation;

namespace IntoChat.Modules.Apps.Tasks;

internal static class TasksDomain
{
    public static (TaskRecord Record, int NextSequence) BuildRecord(
        TasksNeuronState state,
        Caller? caller,
        DateTimeOffset now,
        string title,
        string description,
        string tag,
        string? flowId,
        string[]? allowedContracts,
        string? conversationId)
    {
        var seq = state.NextSequence;
        var taskId = string.Create(CultureInfo.InvariantCulture, $"task-{seq}");
        while (state.Tasks.Any(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal)))
        {
            seq++;
            taskId = string.Create(CultureInfo.InvariantCulture, $"task-{seq}");
        }

        var resolvedOwner = CallerRules.ActsFor(caller) ?? "owner";
        var resolvedConversation = !string.IsNullOrWhiteSpace(conversationId) ? conversationId.Trim() : caller?.Conversation;
        var record = new TaskRecord(
            TaskId: taskId,
            Title: title.Trim(),
            Description: description?.Trim() ?? string.Empty,
            Status: TaskStatus.Queued,
            Owner: resolvedOwner,
            Tag: string.IsNullOrWhiteSpace(tag) ? "Task" : tag.Trim(),
            CreatedAt: now,
            UpdatedAt: now,
            FlowId: string.IsNullOrWhiteSpace(flowId) ? null : flowId.Trim(),
            ConversationId: string.IsNullOrWhiteSpace(resolvedConversation) ? null : resolvedConversation,
            AllowedContracts: allowedContracts is { Length: > 0 } ? [.. allowedContracts] : []);
        return (record, seq + 1);
    }

    public static bool CanExitNeedsYou(Caller caller, BrainId brainId, TaskRecord current)
    {
        var isPerson = Answerer.Of(caller, brainId).IsPerson;
        var isKernel = caller.Actor is Actor.Kernel;
        var isBoundFlow = caller.Via is { } via
            && !string.IsNullOrWhiteSpace(current.FlowId)
            && string.Equals(via.ToString(), current.FlowId, StringComparison.Ordinal);
        return isPerson || isKernel || isBoundFlow;
    }

    public static TaskRecord ResolveConfirmation(TaskRecord current, ConfirmationResolved resolved)
    {
        var pending = current.PendingAsk!;
        if (resolved.Outcome != ConfirmationOutcome.Approved)
        {
            return current with
            {
                Status = TaskStatus.Failed,
                PendingAsk = null,
                ConfirmationPlanId = null,
                Summary = $"Ask {resolved.Outcome}: {resolved.Reason}",
                UpdatedAt = resolved.At,
            };
        }

        var optionIndex = resolved.SelectedOptionIndex is { } idx && idx >= 0 && idx < pending.Options.Length
            ? idx
            : (pending.RecommendedIndex ?? 0);
        var selectedOption = !string.IsNullOrWhiteSpace(resolved.SelectedOption)
            ? resolved.SelectedOption!
            : pending.Options[optionIndex];
        var answer = new TaskAskAnswer(optionIndex, selectedOption, resolved.Approver?.Id ?? "person", resolved.At);
        return current with
        {
            Status = TaskStatus.InProgress,
            PendingAsk = null,
            ConfirmationPlanId = null,
            LastAnswer = answer,
            UpdatedAt = resolved.At,
        };
    }

    public static string ResolvePersonAnswerer(Caller caller, BrainId brainId)
    {
        var answerer = Answerer.Of(caller, brainId);
        var viaInoShell = caller is { Actor: Actor.Person, Inside: true, Conversation: null, For.Principal.Length: > 0 }
            && caller.Brain == brainId
            && caller.Via is { Type: ChatDefaults.ShelfNeuronType or "chat.workspace" or "app.ino" } via
            && via.Brain == brainId;
        if (!answerer.IsPerson && !viaInoShell)
        {
            throw new UnauthorizedAccessException("Only a person may answer a task question (RequiresPerson = true).");
        }
        return answerer.IsPerson ? answerer.Principal.Id : caller.For!.Principal;
    }

    public static (int Index, TaskRecord Task) FindTask(TaskRecord[] tasks, string taskId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        var trimmed = taskId.Trim();
        var index = Array.FindIndex(tasks, t => string.Equals(t.TaskId, trimmed, StringComparison.Ordinal));
        return index >= 0 ? (index, tasks[index]) : throw new KeyNotFoundException($"Task '{trimmed}' was not found.");
    }

    public static void ValidatePrompt(TaskAskPrompt prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt.Question);
        ArgumentNullException.ThrowIfNull(prompt.Options);
        if (prompt.Options.Length < 2) { throw new ArgumentException("A task ask prompt requires at least two options.", nameof(prompt)); }
        if (prompt.Options.Any(string.IsNullOrWhiteSpace)) { throw new ArgumentException("Every task ask option must be non-empty.", nameof(prompt)); }
        if (prompt.RecommendedIndex is { } rec && (rec < 0 || rec >= prompt.Options.Length))
        {
            throw new ArgumentOutOfRangeException(nameof(prompt), rec, "RecommendedIndex must reference an option in Options.");
        }
    }

    public static TaskRecord[] ReplaceAt(TaskRecord[] tasks, int index, TaskRecord updated)
    {
        var next = tasks.ToArray();
        next[index] = updated;
        return next;
    }
}
