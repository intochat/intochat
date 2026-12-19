using DigitalBrain.Units;
using DigitalBrain.Rules;

namespace DigitalBrain.Limits;

public sealed record PolicyDecision(bool Allowed, string DecisionId, string? RuleId, string? Reason);

public enum ProposalStatus
{
    Pending,

    Adopted,

    Denied,

    Refused,
}

public sealed record ProposalOutcome(ProposalStatus Status, string? RuleId, string Text, string? PlanId, string? Reason);

public static class PolicyGuard
{
    public static void Require(PolicyDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.Allowed)
        {
            return;
        }

        var rule = decision.RuleId ?? "policy";
        var reason = decision.Reason ?? "refused by policy";
        throw new RuleViolationException(new Rejected(rule, [rule], [reason]));
    }

    public static async Task<T> Guard<T>(this IPolicies policies, string action, decimal amount, IReadOnlyDictionary<string, string>? facts, Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(call);
        var decision = await policies.Allow(action, amount, facts, ct).ConfigureAwait(false);
        Require(decision);
        try
        {
            return await call(ct).ConfigureAwait(false);
        }
        catch
        {
            await policies.Release(decision.DecisionId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    public static Task Guard(this IPolicies policies, string action, decimal amount, IReadOnlyDictionary<string, string>? facts, Func<CancellationToken, Task> call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        return policies.Guard(action, amount, facts, async token => { await call(token).ConfigureAwait(false); return true; }, ct);
    }
}
