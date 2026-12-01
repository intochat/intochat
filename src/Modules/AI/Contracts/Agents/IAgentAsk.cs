using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Agents;

// One question to an agent (its instructions) on a chosen model, answered with text. The key is the caller's idempotency key:
// the first answer is kept, and asking again under the same key returns it without calling the model again.
[NeuronAlias("ai.ask"), DefaultNeuronType("ai.ask")]
public interface IAgentAsk
{
    [CallTimeout(600000)]
    Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null);
}
