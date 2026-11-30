using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.AI.Agents;

// The record the old agent neuron stored, unchanged so a stored agent still loads (state name "agent").
[ExportableState]
internal sealed record AgentStorage
{
    public long Revision { get; init; }
    public AgentDefinition Definition { get; init; } = new();
    public AiMessage[] Transcript { get; init; } = [];
    public string? Summary { get; init; }
    public AgentRun? ActiveRun { get; init; }
    public AgentRun[] Runs { get; init; } = [];
    public long Version { get; init; }
    public bool Blocked { get; init; }
}

[DigitalBrain.Neurons.Neuron("agent", State = "agent")]
internal sealed class LegacyAgentNeuron : DigitalBrain.Neurons.Neuron<AgentStorage>, ILegacyAgent
{
    internal const string InterruptedError = "Activation ended before the run committed; external tool outcomes may be unknown.";

    // A run the old neuron left open never committed; it reads as interrupted, as the old neuron closed it on activation.
    public Task<AgentState> Read()
    {
        var state = State;
        AgentRun[] runs = state.ActiveRun is { } open ? [.. state.Runs, Interrupted(open)] : state.Runs;
        return Task.FromResult(new AgentState(state.Revision, state.Definition, state.Summary, null, [.. runs])
        {
            Version = state.Version,
            Blocked = state.Blocked,
        });
    }

    public Task<AiMessage[]> Transcript() => Task.FromResult<AiMessage[]>([.. State.Transcript]);

    private static AgentRun Interrupted(AgentRun run) => run with
    {
        Status = AgentRunStatus.Interrupted,
        EndedAt = run.EndedAt ?? run.StartedAt,
        Error = InterruptedError,
        ToolCalls = [.. run.ToolCalls.Select(static call => call.Result is null && call.Code is null
            ? call with { Code = "tool_interrupted", Error = "Execution ended before the tool call completed." } : call)],
    };
}
