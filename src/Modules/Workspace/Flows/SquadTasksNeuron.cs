using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps.Flows;

/// <summary>
/// Starts one <see cref="TaskWorkerFlow"/> per requested task, all at once, each linked to a task on the brain's board that names
/// the calling conversation; the worker posts its result back into that conversation. The conversation comes from the turn's
/// kernel-stamped caller and must be owner-trusted, so a shared room or a foreign brain can never start workers.
/// </summary>
[DigitalBrain.Neurons.Neuron("squad.tasks")]
internal sealed partial class SquadTasksNeuron : DigitalBrain.Neurons.Neuron, ISquadTasks
{
    [Slot(Key = ITasks.DefaultKey)]
    private partial ITasks Board { get; }

    [Slot(Key = IFlows.DefaultKey)]
    private partial IFlows Flows { get; }

    public async Task<SquadFanOut> FanOut(SquadTaskRequest[] tasks)
    {
        var caller = RequireSameBrain();
        var conversationId = ConversationOf(caller.Conversation, Id.Brain)
            ?? throw new UnauthorizedAccessException("Squad tasks start only from a conversation turn of this brain.");
        if (tasks is not { Length: > 0 } || tasks.Length > ISquadTasks.MaxParallel)
        {
            throw new ArgumentException($"Fan out between 1 and {ISquadTasks.MaxParallel} tasks.", nameof(tasks));
        }

        foreach (var task in tasks)
        {
            if (task is null || string.IsNullOrWhiteSpace(task.Title) || string.IsNullOrWhiteSpace(task.Goal))
            {
                throw new ArgumentException("Every squad task needs a title and a goal.", nameof(tasks));
            }
        }

        var view = await Get<IConversation>(new NeuronId(Id.Brain, IConversation.Type, IConversation.KeyOf(conversationId))).Read();
        if (view.TrustPosture != ThreadTrustPosture.OwnerTrusted)
        {
            throw new UnauthorizedAccessException("Squad tasks start only from owner-trusted conversations.");
        }

        var board = Board;
        var flows = Flows;
        var started = await Task.WhenAll(tasks.Select(async task =>
        {
            var flowKey = Guid.NewGuid().ToString("N");
            var flowId = new NeuronId(Id.Brain, TaskWorkerFlow.Alias, flowKey).ToString();
            var contracts = TaskWorkerFlow.ResolveContracts(task.Contracts);
            var record = await board.Create(
                title: task.Title.Trim(),
                description: task.Goal.Trim(),
                tag: "Squad",
                flowId: flowId,
                allowedContracts: contracts,
                conversationId: conversationId.Value);
            var inner = new TaskWorkerInner
            {
                TaskId = record.TaskId,
                Goal = task.Goal.Trim(),
                Contracts = contracts,
                ConversationId = conversationId.Value,
            };
            await flows.Start(TaskWorkerFlow.Alias, task.Title.Trim(), null, JsonSerializer.Serialize(inner, TaskWorkerFlow.Json), flowId: flowKey);
            return new SquadTaskStarted(record.TaskId, flowId, record.Title);
        }));

        return new SquadFanOut(conversationId.Value, started);
    }

    // "{brain}/conversations/{id}" of this brain only.
    internal static ConversationId? ConversationOf(string? stamped, BrainId brain)
    {
        var prefix = brain.Value + "/conversations/";
        if (string.IsNullOrWhiteSpace(stamped) || !stamped.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        return ConversationId.TryParse(stamped[prefix.Length..], out var id) ? id : null;
    }
}
