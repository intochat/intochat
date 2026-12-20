using DigitalBrain.Brains;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Limits;

internal static class PolicyProposalHelper
{
    public static (ProposalOutcome? Error, PolicyRule? Prepared) Prepare(
        PolicyRule rule, IReadOnlyList<ActionDescriptor> declaredActions)
    {
        if (string.IsNullOrWhiteSpace(rule.Id))
        {
            return (new ProposalOutcome(ProposalStatus.Refused, null, string.Empty, null, "grammar: rule id must not be empty."), null);
        }
        if (declaredActions.FirstOrDefault(a => string.Equals(a.Name, rule.Action, StringComparison.Ordinal)) is not { } declared)
        {
            return (new ProposalOutcome(ProposalStatus.Refused, rule.Id, string.Empty, null, $"grammar: action '{rule.Action}' is not declared by any module."), null);
        }
        string text;
        try { text = PolicyGrammar.Render(rule, declared); }
        catch (PolicyGrammarException error) { return (new ProposalOutcome(ProposalStatus.Refused, rule.Id, string.Empty, null, error.Message), null); }
        return (null, rule with { Text = text });
    }
}

[Neuron("policies")]
public sealed class PoliciesNeuron : Neuron<PoliciesState>, IPolicies
{
    public async Task<ProposalOutcome> Propose(PolicyRule rule, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CallerAdmission.RequireNotAppCaller(PersonOnly);
        var (error, prepared) = PolicyProposalHelper.Prepare(rule, DeclaredActions);
        if (error is not null) { return error; }
        var plan = new ConfirmationPlan($"policy:{prepared!.Id}:{Guid.NewGuid():N}", ConfirmationAction.Other, Destructive: false,
            Title: "Adopt a promise", Body: prepared.Text, ApproveLabel: "Allow", DenyLabel: "Deny", TargetLabel: prepared.Action)
        { RequiresPerson = true };
        var pending = new PendingProposal(plan.Id, prepared);
        await Save(State.StageProposal(pending), [new PolicyProposed(prepared.Id, plan.Id, prepared.Text)]).ConfigureAwait(true);
        var immediate = await Context.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain)).Request(plan).ConfigureAwait(true);
        if (immediate is null) { return new ProposalOutcome(ProposalStatus.Pending, prepared.Id, prepared.Text, plan.Id, null); }
        if (!immediate.Approved)
        {
            await Save(State.DenyProposal(pending.PlanId), [new StateChanged(Id.ToString(), "policy.denied")]).ConfigureAwait(true);
            return new ProposalOutcome(ProposalStatus.Denied, prepared.Id, prepared.Text, plan.Id, immediate.Reason.ToString());
        }
        var (next, adopted) = State.AdoptProposal(pending, Context.Time.GetUtcNow());
        await Save(next, [new PolicyAdopted(adopted.Id, adopted.Action, adopted.Text)]).ConfigureAwait(true);
        return new ProposalOutcome(ProposalStatus.Adopted, prepared.Id, prepared.Text, plan.Id, null);
    }

    [On]
    public async Task OnResolved(ConfirmationResolved resolved, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (State.Pending.FirstOrDefault(p => p.PlanId == resolved.PlanId) is not { } pending) { return; }
        var outcome = await Context.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain)).Outcome(resolved.PlanId).ConfigureAwait(true);
        if (outcome is null) { return; }
        if (!outcome.Approved)
        {
            await Save(State.DenyProposal(pending.PlanId), [new StateChanged(Id.ToString(), "policy.denied")]).ConfigureAwait(true);
            return;
        }
        var (next, adopted) = State.AdoptProposal(pending, Context.Time.GetUtcNow());
        await Save(next, [new PolicyAdopted(adopted.Id, adopted.Action, adopted.Text)]).ConfigureAwait(true);
    }

    public async Task<PolicyDecision> Allow(string action, decimal amount, IReadOnlyDictionary<string, string>? facts = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var decisionId = Guid.NewGuid().ToString("N");
        var (next, violated) = State.TryReserve(decisionId, action, amount, facts, Context.Time.GetUtcNow());
        if (violated is not null)
        {
            await Save(next!, [new PolicyRefused(action, amount, violated.Id)]).ConfigureAwait(true);
            return new PolicyDecision(false, decisionId, violated.Id, violated.Text);
        }
        if (next is not null) { await Save(next, [new StateChanged(Id.ToString(), "policy.reserved")]).ConfigureAwait(true); }
        return new PolicyDecision(true, decisionId, null, null);
    }

    public Task Release(string decisionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decisionId);
        return State.ReleaseReservation(decisionId, Context.Time.GetUtcNow()) is { } next
            ? Save(next, [new StateChanged(Id.ToString(), "policy.released")]) : Task.CompletedTask;
    }

    public Task Retire(string ruleId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        CallerAdmission.RequireNotAppCaller(PersonOnly);
        return State.RetireRule(ruleId) is { } next ? Save(next, [new PolicyRetired(ruleId)]) : Task.CompletedTask;
    }

    public Task<IReadOnlyList<PolicyRule>> List(CancellationToken ct = default) => Task.FromResult(State.Rules);
    public Task<IReadOnlyList<ActionDescriptor>> Actions(CancellationToken ct = default) => Task.FromResult(DeclaredActions);
    protected override Task OnActivate(CancellationToken cancellationToken) => Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain));
    private IReadOnlyList<ActionDescriptor> DeclaredActions => Seat.Services.GetService(typeof(IReadOnlyList<ActionDescriptor>)) as IReadOnlyList<ActionDescriptor> ?? [];
    private const string PersonOnly = "An app cannot propose or retire a promise; promises are the person's.";
}
