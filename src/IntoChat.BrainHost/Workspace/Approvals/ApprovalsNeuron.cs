using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.Units;

namespace IntoChat.Modules.Apps.Approvals;

[Neuron("approvals"), StatelessNeuron]
public sealed class ApprovalsNeuron(ISynapseHost? synapseHost = null, CallerAuthority? edge = null) : Neuron, IApprovals
{
    private const string InstallPlanPrefix = "install:";

    public async Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default)
    {
        var caller = RequireSameBrain(() => new UnauthorizedAccessException("Only signed-in callers within the same brain can read pending approvals."));
        ConfirmationRequested[] pending;
        using (caller.Actor is Actor.Scheduler ? edge?.Enter(edge.Kernel(Id.Brain)) : null)
        {
            pending = await Context.Get<IConfirmations>(IConfirmations.Of(Id.Brain)).Pending().WaitAsync(ct);
        }
        if (pending.Length == 0) { return []; }
        var staged = synapseHost is null
            ? []
            : (await synapseHost.List(Id.Brain, ct)).Where(static source => source.Status == DeployStatus.Staged).ToArray();
        var now = Context.Time.GetUtcNow();
        var classified = pending
            .Where(request => request.ExpiresAt > now)
            .Select(request => Classify(request, staged))
            .OfType<Approval>();
        return [.. classified.DistinctBy(approval => approval.PlanId).OrderBy(approval => approval.Requested)];
    }

    private static Approval? Classify(ConfirmationRequested item, DeployedSource[] staged)
    {
        var req = item.Request;
        var subject = req.Subject ?? req.Title;
        var requested = item.ExpiresAt - (req.Timeout ?? ConfirmationRequest.DefaultTimeout);
        if (staged.FirstOrDefault(source => source.SourceKey == subject || source.Aliases.Contains(subject, StringComparer.Ordinal)) is { } unit)
        {
            return new(req.Id, ApprovalKind.SynapseStaged, unit.SourceKey, req.Title, req.Body, requested, item.ExpiresAt, "");
        }
        if (req.Id.StartsWith(InstallPlanPrefix, StringComparison.Ordinal))
        {
            return new(req.Id, ApprovalKind.SynapseStaged, subject, req.Title, req.Body, requested, item.ExpiresAt, "");
        }
        if (req.Id.StartsWith("cf-", StringComparison.Ordinal))
        {
            return new(req.Id, ApprovalKind.StorageWrite, subject, req.Title, req.Body, requested, item.ExpiresAt, "");
        }
        if (req.Id.StartsWith("grant:", StringComparison.Ordinal) || req.Id.StartsWith("root:", StringComparison.Ordinal))
        {
            return new(req.Id, ApprovalKind.Grant, subject, req.Title, req.Body, requested, item.ExpiresAt, "");
        }
        return new(req.Id, ApprovalKind.Other, subject, req.Title, req.Body, requested, item.ExpiresAt, "");
    }
}
