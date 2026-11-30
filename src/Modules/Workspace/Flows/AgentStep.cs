using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Flows;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps.Flows;

// The state an agent step keeps: the run it waits on, the reply that ended it, or the error that failed it.
public abstract class AgentInner
{
    public string? AgentStep { get; set; }

    public string? RunId { get; set; }

    public string? Reply { get; set; }

    public string? AgentError { get; set; }
}

// The neuron type an agent step's conversation has: the AI module's "conversation" unless a host (a test) registers another.
public sealed class AgentStepOptions
{
    public const string DefaultConversationType = IConversation.Type;

    public string ConversationType { get; init; } = DefaultConversationType;
}

// A flow whose steps may ask the model. Ask starts a run on the flow's own one-seat conversation
// ({brain}/{AgentStepOptions.ConversationType}/flow-conv/{flowKey}) and returns an External wait; ConversationChanged
// reads the completed or failed run (by run id), stores the reply or error, and resumes the step, and the next step
// fails the flow with that error. The reply is written to the inner state the resume saves.
public abstract class AgentFlow<T>(AgentStepOptions? options = null) : Flow<T> where T : AgentInner, new()
{
    private const string SeatId = "flow";

    private static readonly AgentDefinition FlowAgent = new()
    {
        DisplayName = "Flow agent",
        Description = "Answers one step of a flow.",
        Instructions = "You answer one step of a durable flow. Reply with exactly what the step asks for, as JSON when it asks for JSON.",
    };

    private NeuronId ConversationNeuronId => new(Id.Brain, options?.ConversationType ?? AgentStepOptions.DefaultConversationType, "flow-conv/" + Id.Key);

    private IConversation Conversation => Context.Get<IConversation>(ConversationNeuronId);

    /// <summary>
    /// Builds the <see cref="AgentDefinition"/> seated for <paramref name="step"/>.
    /// Override to equip a flow worker with a least-privilege <see cref="AgentDefinition.Contracts"/> subset.
    /// </summary>
    protected virtual AgentDefinition BuildAgentDefinition(string step, T inner) => FlowAgent;

    protected abstract Task<StepResult<T>> RunStep(string step, T inner, CancellationToken ct);

    protected sealed override Task<StepResult<T>> Run(string step, T inner, CancellationToken ct)
    {
        if (inner.AgentError is { } error) { throw new FlowFailed(inner.AgentStep ?? step, error); }
        return RunStep(step, inner, ct);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await Context.Wires.Ensure<ConversationChanged>(ConversationNeuronId);
        await base.OnActivate(cancellationToken);
    }

    protected async Task<StepResult<T>> Ask(string step, T inner, string prompt)
    {
        var conversation = Conversation;
        await conversation.Seat(SeatId, BuildAgentDefinition(step, inner));

        // The message id names this ask by the run before it, so a replayed step (its wait not saved yet) gets back the run it
        // already started instead of starting a second one, and a new ask after that run starts a new one.
        // The new run id stays local until the step returns: an interruption journals the inner state as it is, and a saved
        // id would give the replay a new message id and so a second run.
        var messageId = $"{step}/after/{inner.RunId ?? "none"}";
        var runId = await conversation.Say(prompt, messageId: messageId)
            ?? throw new FlowFailed(step, "the flow's conversation started no run");
        var finished = Ended(await conversation.Read(), runId);

        inner.AgentStep = step;
        inner.RunId = runId;
        inner.Reply = null;
        inner.AgentError = null;
        if (finished is null)
        {
            return inner.WaitExternal(step);
        }

        if (finished.Status == AgentRunStatus.Completed)
        {
            inner.Reply = finished.Reply ?? "";
            return inner.Advance();
        }

        inner.AgentError = FailureMessageOf(finished);
        throw new FlowFailed(step, inner.AgentError);
    }

    // Only the run this step's Ask started ends the wait: another run on the conversation ending (an earlier ask's) is ignored.
    [On]
    public async Task OnConversationChanged(ConversationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (WaitingStep() is not { } step || State.Inner.RunId is not { } runId) { return; }
        if (Ended(await Conversation.Read(), runId) is not { } run) { return; }

        if (run.Status == AgentRunStatus.Completed)
        {
            State.Inner.Reply = run.Reply ?? "";
        }
        else
        {
            State.Inner.AgentError = FailureMessageOf(run);
        }

        await Resume(step, WaitOutcome.Arrived, ConversationNeuronId.ToString());
    }

    private static AgentRun? Ended(ConversationView view, string runId)
        => view.Active?.RunId == runId
            ? null
            : view.Runs.LastOrDefault(run => string.Equals(run.RunId, runId, StringComparison.Ordinal) && run.Status != AgentRunStatus.Running);

    private string? WaitingStep()
        => State is { Status: FlowStatus.Waiting, Waiting: { Reason: WaitReason.External } waiting } && waiting.Step == State.Inner.AgentStep
            ? waiting.Step : null;

    private static string FailureMessageOf(AgentRun run)
        => run.Status == AgentRunStatus.Cancelled
            ? "the agent run was cancelled"
            : (run.Error ?? "the agent run failed");

    // The JSON object in an agent's reply, read by ModelReply: a fenced or prefaced reply still parses, one with none fails the step.
    internal static JsonElement ParseReply(string step, string? reply)
    {
        var text = reply ?? throw new FlowFailed(step, "the agent did not reply");
        try { return ModelReply.Object(text); }
        catch (InvalidDataException error) { throw new FlowFailed(step, $"the agent's reply is not JSON: {error.Message}"); }
    }
}
