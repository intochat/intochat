using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Cli;

[GenerateSerializer, Alias("agent.antigravity-state")]
public sealed record AntigravityState
{
    [Id(0)] public string? ConversationId { get; set; }
    [Id(1)] public int? LastExitCode { get; set; }
    [Id(2)] public int LastElapsedMs { get; set; }
    [Id(3)] public DateTimeOffset? LastExecutedAt { get; set; }
}

[Neuron(IAntigravityAgent.TypeName, State = "agent.antigravity")]
public sealed partial class AntigravityNeuron(IExternalAgent agent) : Neuron<AntigravityState>, IAntigravityAgent
{
    private readonly IExternalAgent _agent = agent ?? throw new ArgumentNullException(nameof(agent));

    public async Task<AgentReply> Ask(AgentTurn turn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        var reply = await _agent.RunTurnAsync(turn, State.ConversationId, ct).ConfigureAwait(true);
        var nextConversationId = reply.ConversationId ?? State.ConversationId;
        var next = State with
        {
            ConversationId = nextConversationId,
            LastExitCode = reply.ExitCode,
            LastElapsedMs = reply.ElapsedMs,
            LastExecutedAt = Context?.Time.GetUtcNow() ?? DateTimeOffset.UtcNow,
        };
        await Save(next, new ExternalAgentReplied(IAntigravityAgent.TypeName, nextConversationId, reply.ExitCode, reply.ElapsedMs, reply.Succeeded)).ConfigureAwait(true);
        return reply;
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<string?> CurrentConversationId(CancellationToken ct = default)
        => Task.FromResult(State.ConversationId);

    public Task<AgentReply> AskPrompt(string prompt, string? model = null, string? effort = null, string? workingDirectory = null, CancellationToken ct = default)
        => Ask(new AgentTurn(prompt, model, effort, workingDirectory), ct);

    public async Task ResetSession(CancellationToken ct = default)
    {
        var previous = State.ConversationId;
        await Store(State with { ConversationId = null }).ConfigureAwait(true);
        if (_agent is AntigravityAgent concrete)
        {
            await concrete.EvictWarmSessionAsync(previous).ConfigureAwait(true);
        }
    }
}
