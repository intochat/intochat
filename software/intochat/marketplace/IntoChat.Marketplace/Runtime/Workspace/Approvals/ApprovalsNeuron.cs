using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.Invocation;
using IntoChat.Units;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps.Approvals;

internal static class ApprovalsBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IApprovals>(
            "approvals",
            static (sp, id) => new ApprovalsNeuron(
                id,
                sp,
                sp.GetService<ISynapseHost>(),
                sp.GetService<CallerAuthority>(),
                sp.GetService<ICallerAmbient>(),
                sp.GetService<TimeProvider>()));
    }
}

[Neuron("approvals"), StatelessNeuron]
public sealed class ApprovalsNeuron(
    NeuronId id,
    IServiceProvider services,
    ISynapseHost? synapseHost = null,
    CallerAuthority? edge = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? clock = null) : INeuron, IApprovals
{
    private const string InstallPlanPrefix = "install:";

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    public async Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default)
    {
        var caller = callerAmbient?.Current;
        if (caller is null || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only signed-in callers within the same brain can read pending approvals.");
        }
        ConfirmationRequested[] pending;
        using (caller.Actor is Actor.Scheduler ? edge?.Enter(edge.Kernel(Id.Brain)) : null)
        {
            var target = IConfirmations.Of(Id.Brain);
            var confirmations = ContractGrainBridge.TryResolve(services, typeof(IConfirmations), target, out var resolved) && resolved is IConfirmations typed
                ? typed
                : services.GetRequiredService<INeuronProxies>().Get<IConfirmations>(target);
            pending = await confirmations.Pending().WaitAsync(ct);
        }
        if (pending.Length == 0) { return []; }
        var staged = synapseHost is null
            ? []
            : (await synapseHost.List(Id.Brain, ct)).Where(static source => source.Status == DeployStatus.Staged).ToArray();
        var now = (clock ?? TimeProvider.System).GetUtcNow();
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
