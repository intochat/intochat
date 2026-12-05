using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Apps.Approvals;

// The brain's approval list over the confirmation inbox. It keeps nothing: Pending reads the inbox and names what raised each
// plan (a staged synapse, a storage action, a grant or other). It never answers a plan: the trusted edge does, and the raiser
// reacts to ConfirmationResolved itself.
[Neuron("approvals"), StatelessNeuron]
public sealed class ApprovalsNeuron(ISynapseHost? synapseHost = null) : Neuron, IApprovals
{
    private NeuronId InboxId => new(Id.Brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey);

    public async Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default)
    {
        RequireSameBrain(() => new UnauthorizedAccessException("Only signed-in callers within the same brain can read pending approvals."));
        var inbox = await Context.Get<IConfirmationInbox>(InboxId).Read().WaitAsync(ct);
        if (inbox.Pending.Length == 0) { return []; }
        DeployedSource[] staged = [];
        if (synapseHost is not null)
        {
            staged = (await synapseHost.List(Id.Brain, ct)).Where(static source => source.Status == DeployStatus.Staged).ToArray();
        }
        var now = Context.Time.GetUtcNow();
        var classified = inbox.Pending
            .Where(request => request.ExpiresAt > now)
            .Select(request => Classify(request, staged))
            .OfType<Approval>();
        return [.. classified.DistinctBy(approval => approval.PlanId).OrderBy(approval => approval.Requested)];
    }

    // DigitalBrain.InstallsNeuron names each install ask's plan "install:{alias}:{id}".
    private const string InstallPlanPrefix = "install:";

    private static Approval? Classify(ConfirmationRequested request, DeployedSource[] staged)
    {
        var plan = request.Plan;
        var requested = request.ExpiresAt - plan.Expiry;
        Approval Of(ApprovalKind kind, string subject, string title, string detail, string traceId)
            => new(request.PlanId, kind, subject, title, detail, requested, request.ExpiresAt, traceId);

        if (staged.FirstOrDefault(source => source.SourceKey == plan.TargetLabel || source.Aliases.Contains(plan.TargetLabel, StringComparer.Ordinal)) is { } unit)
        {
            return Of(ApprovalKind.SynapseStaged, unit.SourceKey, plan.Title, plan.Body, "");
        }

        // Any install ask the framework's installs neuron raises (plan "install:{alias}:{id}", its body the needs sentence)
        // or an explicit SynapseInstallKind plan is consent to a synapse/behavior unit's needs.
        if (request.PlanId.StartsWith(InstallPlanPrefix, StringComparison.Ordinal)
            || string.Equals(plan.Kind, ConfirmationPlan.SynapseInstallKind, StringComparison.Ordinal))
        {
            var subject = !string.IsNullOrWhiteSpace(plan.Subject) ? plan.Subject : plan.TargetLabel;
            return Of(ApprovalKind.SynapseStaged, subject, plan.Title, plan.Body, "");
        }

        if (plan.Action is ConfirmationAction.Delete or ConfirmationAction.Move or ConfirmationAction.Copy or ConfirmationAction.Rename or ConfirmationAction.Overwrite)
        {
            return Of(ApprovalKind.StorageWrite, plan.TargetLabel, plan.Title, plan.Body, "");
        }

        if (plan.TargetLabel.StartsWith("grant:", StringComparison.Ordinal))
        {
            return Of(ApprovalKind.Grant, plan.TargetLabel["grant:".Length..], plan.Title, plan.Body, "");
        }

        return Of(ApprovalKind.Other, plan.TargetLabel, plan.Title, plan.Body, "");
    }
}
