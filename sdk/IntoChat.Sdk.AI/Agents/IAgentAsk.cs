using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans;
using GiTurnReceipt = IntoChat.Sdk.AI.Knowledge.GiTurnReceipt;

namespace IntoChat.Sdk.AI.Agents;

[GenerateSerializer, Alias("ai.ask-request")]
public sealed record AgentAskRequest(
    [property: Id(0)] string Prompt, [property: Id(1)] string? Instructions = null, [property: Id(2)] string? SpecialistHandle = null,
    [property: Id(3)] string[]? Contracts = null, [property: Id(4)] string[]? ToolSources = null, [property: Id(5)] string? MemoryScope = null,
    [property: Id(6)] string? ResponseSchemaJson = null, [property: Id(7)] string? Model = null, [property: Id(8)] int MaxSteps = 8);

[GenerateSerializer, Alias("ai.ask-result")]
public sealed record AgentAskResult(
    [property: Id(0)] string Answer,
    [property: Id(1)] string? ModelId = null,
    [property: Id(2)] string[]? ToolsCalled = null,
    [property: Id(3)] GiTurnReceipt? Receipt = null);

[GenerateSerializer, Immutable, Alias("assistant.turn-event")]
public sealed record AssistantTurnEvent(
    [property: Id(0)] string ReplyId,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Text,
    [property: Id(3)] string? ModelId = null,
    [property: Id(4)] string? ToolName = null);

[NeuronAlias("ai.ask"), DefaultNeuronType("ai.ask")]
public interface IAgentAsk : IGrainWithStringKey
{
    [ResponseTimeout("00:10:00")]
    [Description("Ask an agent one idempotent question (optionally with scoped MCP toolSources) and persist the answer under this neuron key.")]
    Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null);

    [ResponseTimeout("00:10:00")]
    [Description("Invoke a bounded, capability-scoped agent step from a C# skill or workflow with explicit neuron contracts, memory scope, or structured JSON schema.")]
    Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default);

    [ResponseTimeout("00:10:00")]
    [Description("Stream progressive LLM response tokens and tool events back to the caller/UI via Orleans IAsyncEnumerable.")]
    IAsyncEnumerable<AssistantTurnEvent> StreamAsk(AgentAskRequest request, CancellationToken ct = default);
}
