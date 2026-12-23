using IntoChat.Contracts;

namespace IntoChat.Limits;

[NeuronAlias("policies"), DefaultNeuronType("policies")]
public interface IPolicies
{
    static string Key(string brainId) => $"{brainId}/policies/default";

    Task<ProposalOutcome> Propose(PolicyRule rule, CancellationToken ct = default);

    Task<PolicyDecision> Allow(string action, decimal amount, IReadOnlyDictionary<string, string>? facts, CancellationToken ct = default);

    Task Release(string decisionId, CancellationToken ct = default);

    Task Retire(string ruleId, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<PolicyRule>> List(CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<ActionDescriptor>> Actions(CancellationToken ct = default);
}
