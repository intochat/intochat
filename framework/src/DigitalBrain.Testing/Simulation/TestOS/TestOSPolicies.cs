using DigitalBrain.Limits;

namespace DigitalBrain.Testing;

public static class TestOSPolicyExtensions
{
    public static async Task<PolicyRule> AdoptPolicy(this TestOS os, string brainId, PolicyRule rule, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(rule);
        var policies = os.Get<IPolicies>(NeuronId.Parse(IPolicies.Key(brainId)));
        var outcome = await policies.Propose(rule, ct);
        if (outcome.Status != ProposalStatus.Pending)
        {
            throw new InvalidOperationException($"The proposal was {outcome.Status}: {outcome.Reason}");
        }

        await os.Confirmations.Approve(outcome.PlanId!);
        await os.Idle();
        return (await policies.List(ct)).Single(r => r.Id == rule.Id);
    }
}
