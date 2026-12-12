using System.ComponentModel;
using DigitalBrain.Contracts;
using Orleans;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Bounded, capability-scoped Plane-1 skill/workflow request to invoke an agent under a durable idempotency key.
/// </summary>
[GenerateSerializer, Alias("ai.ask-request")]
public sealed record AgentAskRequest(
    [property: Id(0)] string Prompt,
    [property: Id(1)] string? Instructions = null,
    [property: Id(2)] string? SpecialistHandle = null,
    [property: Id(3)] string[]? Contracts = null,
    [property: Id(4)] string[]? ToolSources = null,
    [property: Id(5)] string? MemoryScope = null,
    [property: Id(6)] string? ResponseSchemaJson = null,
    [property: Id(7)] string? Model = null,
    [property: Id(8)] int MaxSteps = 8);

/// <summary>
/// Idempotent Plane-1 skill/workflow outcome returned by <see cref="IAgentAsk.AskAgent"/>.
/// </summary>
[GenerateSerializer, Alias("ai.ask-result")]
public sealed record AgentAskResult(
    [property: Id(0)] string Answer,
    [property: Id(1)] string? ModelId = null,
    [property: Id(2)] string[]? ToolsCalled = null);

// One question to an agent (its instructions or specialist handle) on a chosen model, answered with text or structured JSON.
// The neuron key is the caller's idempotency key: the first answer is persisted, and asking again under the same key returns it
// without calling the model or re-running tools again.
[NeuronAlias("ai.ask"), DefaultNeuronType("ai.ask")]
public interface IAgentAsk
{
    [CallTimeout(600000)]
    [Description("Ask an agent one idempotent question (optionally with scoped MCP toolSources) and persist the answer under this neuron key.")]
    Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null);

    [CallTimeout(600000)]
    [Description("Invoke a bounded, capability-scoped agent step from a C# skill or workflow with explicit neuron contracts, memory scope, or structured JSON schema.")]
    Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default);
}
