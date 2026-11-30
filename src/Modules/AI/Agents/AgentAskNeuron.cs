using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Agents;

[GenerateSerializer, Alias("ai.ask-state")]
internal sealed record AgentAskState([property: Id(0)] string? Answer)
{
    public AgentAskState() : this((string?)null) { }
}

// The key is the caller's idempotency key: the answer is stored before it is returned, so a repeated ask (after a crash or a
// retry) returns the same text and the model is called once.
[Neuron("ai.ask")]
internal sealed class AgentAskNeuron(IModelInference inference) : Neuron<AgentAskState>, IAgentAsk
{
    public async Task<string> Ask(string instructions, string question, string? model = null)
    {
        if (State.Answer is { } kept) { return kept; }
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        AiMessage[] messages = [new("system", [new AiText(instructions ?? "")]), new("user", [new AiText(question)])];
        var result = await inference.Generate(new InferenceRequest(messages), string.IsNullOrWhiteSpace(model) ? null : new ModelId(model), CancellationToken.None, Id.Brain.Value);
        var answer = string.Join("\n", result.Messages.SelectMany(message => message.Content).OfType<AiText>().Select(text => text.Text)).Trim();
        await Store(new AgentAskState(answer));
        return answer;
    }
}
