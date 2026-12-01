using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.AI.Agents;

// The old agent neuron, read-only: a conversation imports the history an earlier version kept under its conversations key once
// (LegacyImport). Nothing writes it; OWED.md names it for deletion with the import.
[NeuronAlias("agent"), DefaultNeuronType("agent")]
public interface ILegacyAgent
{
    [ReadOnlyCall] Task<AgentState> Read();

    [ReadOnlyCall] Task<AiMessage[]> Transcript();
}
