using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Apps.Approvals;

[Neuron("approvals"), StatelessNeuron]
public sealed class ApprovalsNeuron(ISynapseHost? synapseHost = null) : Neuron, IApprovals
{
    private const string InstallPlanPrefix = "install:";

    private NeuronId InboxId => new(Id.Brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey);

    public async Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default)
    {
        RequireSameBrain(() => new UnauthorizedAccessException("Only signed-in callers within the same brain can read pending approvals."));
        var inbox = await Context.Get<IConfirmationInbox>(InboxId).Read().WaitAsync(ct);
        if (inbox.Pending.Length == 0) { return []; }
        var staged = synapseHost is null
            ? []
            : (await synapseHost.List(Id.Brain, ct)).Where(static source => source.Status == DeployStatus.Staged).ToArray();
        var now = Context.Time.GetUtcNow();
        var classified = inbox.Pending
            .Where(request => request.ExpiresAt > now)
            .Select(request => Classify(request, staged))
            .OfType<Approval>();
        return [.. classified.DistinctBy(approval => approval.PlanId).OrderBy(approval => approval.Requested)];
    }

    private static Approval? Classify(ConfirmationRequested request, DeployedSource[] staged)
    {
        var plan = request.Plan;
        var requested = request.ExpiresAt - plan.Expiry;
        if (staged.FirstOrDefault(source => source.SourceKey == plan.TargetLabel || source.Aliases.Contains(plan.TargetLabel, StringComparer.Ordinal)) is { } unit)
        {
            return new(request.PlanId, ApprovalKind.SynapseStaged, unit.SourceKey, plan.Title, plan.Body, requested, request.ExpiresAt, "");
        }
        if (request.PlanId.StartsWith(InstallPlanPrefix, StringComparison.Ordinal)
            || string.Equals(plan.Kind, ConfirmationPlan.SynapseInstallKind, StringComparison.Ordinal))
        {
            var subject = !string.IsNullOrWhiteSpace(plan.Subject) ? plan.Subject : plan.TargetLabel;
            return new(request.PlanId, ApprovalKind.SynapseStaged, subject, plan.Title, plan.Body, requested, request.ExpiresAt, "");
        }
        if (plan.Action is ConfirmationAction.Delete or ConfirmationAction.Move or ConfirmationAction.Copy or ConfirmationAction.Rename or ConfirmationAction.Overwrite)
        {
            return new(request.PlanId, ApprovalKind.StorageWrite, plan.TargetLabel, plan.Title, plan.Body, requested, request.ExpiresAt, "");
        }
        if (string.Equals(plan.Kind, ConfirmationPlan.FolderRootGrantKind, StringComparison.Ordinal))
        {
            var subject = !string.IsNullOrWhiteSpace(plan.Subject) ? plan.Subject : plan.TargetLabel;
            return new(request.PlanId, ApprovalKind.Grant, subject, plan.Title, plan.Body, requested, request.ExpiresAt, "");
        }
        if (plan.TargetLabel.StartsWith("grant:", StringComparison.Ordinal))
        {
            return new(request.PlanId, ApprovalKind.Grant, plan.TargetLabel["grant:".Length..], plan.Title, plan.Body, requested, request.ExpiresAt, "");
        }
        return new(request.PlanId, ApprovalKind.Other, plan.TargetLabel, plan.Title, plan.Body, requested, request.ExpiresAt, "");
    }
}
