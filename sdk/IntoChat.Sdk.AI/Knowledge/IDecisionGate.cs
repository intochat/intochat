using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Models;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI.Knowledge;

[GenerateSerializer, Immutable, Alias("os.ai.gi-turn-receipt")]
public sealed record GiTurnReceipt(
    [property: Id(0)] string TurnId,
    [property: Id(1)] bool Allowed,
    [property: Id(2)] string? Reason = null,
    [property: Id(3)] DateTimeOffset EvaluatedUtc = default);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IDecisionGate : INeuron
{
    public const string TypeName = "os.ai.decision-gate";
    public const string DefaultKey = "default";

    Task<GiTurnReceipt> EvaluateTurnAsync(string conversationId, string agentHandle, string prompt, CancellationToken ct = default);
}
