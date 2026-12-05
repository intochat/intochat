using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.SystemOne;

// A System One model (TypeSafe Jev): state in, typed decisions out. Not a chat model: it never
// generates strings, so it cannot be asked through ILLM. It decides, and code branches on the answer.
[NeuronAlias("ai.systemone"), DefaultNeuronType("ai.systemone")]
public interface ISystemOne
{
    // One System One neuron per brain (R4-19: a brain-scoped singleton is keyed main).
    static string Key(string brainId) => $"{brainId}/main";

    [DigitalBrain.Contracts.Interleaves] Task<SystemOneResult> Ask(SystemOneRequest request, CancellationToken ct = default);

    /// <summary>
    /// Fast System-1 conversation router combining &lt;1ms VENN precedent lookup and Jev classification.
    /// </summary>
    [DigitalBrain.Contracts.Interleaves] Task<ConversationRouteDecision> RouteConversationAsync(ConversationRouteRequest request, CancellationToken ct = default);
}

public sealed record ConversationRouteRequest(
    string ConversationKey,
    string UserMessage,
    string[] AvailableAgents);

public sealed record ConversationRouteDecision(
    string RouteKind,
    string? TargetAgent = null,
    double Confidence = 1.0,
    string Model = "venn-local");
