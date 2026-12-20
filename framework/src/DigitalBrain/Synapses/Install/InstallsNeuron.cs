using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Units;

internal static class InstallsHelper
{
    public static bool CheckResolved(SynapseCatalog? source, string alias, string expectedHash, out SynapseNeeds? needs, out string? denyReason)
    {
        if (source is null || !source.States.ContainsKey(alias)) { needs = null; denyReason = "unknown alias"; return false; }
        needs = source.NeedsOf(alias);
        if (!string.Equals(needs.Hash(), expectedHash, StringComparison.Ordinal)) { needs = null; denyReason = "superseded"; return false; }
        denyReason = null;
        return true;
    }
}

[Neuron("synapse.installs")]
public sealed partial class InstallsNeuron(ISynapseCatalogSource catalog) : Neuron<InstallsState>, IInstalls
{
    public async Task<InstallOutcome> Install(InstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (sentence, problem, sourceCatalog) = await Check(request, ct).ConfigureAwait(true);
        if (problem is not null) { return new InstallOutcome(InstallStatus.Refused, sentence, problem); }
        var (alias, bindings) = (request.Alias, request.Bindings ?? new Dictionary<string, string>());
        var needs = sourceCatalog!.NeedsOf(alias);
        var hash = needs.Hash();
        if (State.FindRecord(alias) is { } existing && existing.NeedsHash == hash)
        {
            var status = InstallStatus.Unchanged;
            if (!InstallsState.HasSameBindings(existing.Bindings, bindings)) { await Save(State.Rebind(existing, bindings), [new Installed(alias, hash)]).ConfigureAwait(true); status = InstallStatus.Updated; }
            return new InstallOutcome(status, sentence, await Wire(alias, ct, sourceCatalog).ConfigureAwait(true));
        }
        var plan = new ConfirmationPlan($"install:{alias}:{Guid.NewGuid():N}", ConfirmationAction.Other, Destructive: false, Title: alias, Body: sentence, ApproveLabel: "Allow", DenyLabel: "Deny", TargetLabel: alias) { RequiresPerson = true, Kind = ConfirmationPlan.SynapseInstallKind, Subject = alias };
        var pending = new PendingInstall(plan.Id, alias, new Dictionary<string, string>(bindings, StringComparer.Ordinal), hash, sentence);
        await Save(State.StagePending(pending), [new InstallRequested(alias, plan.Id)]).ConfigureAwait(true);
        var immediate = await Context.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain)).Request(plan).ConfigureAwait(true);
        if (immediate is null) { return new InstallOutcome(InstallStatus.Pending, sentence, plan.Id); }
        if (!immediate.Approved)
        {
            var reason = immediate.Outcome == ConfirmationOutcome.Expired ? ConfirmationDenyReason.Expired.ToString() : immediate.Reason.ToString();
            await Save(State.RemovePendingPlan(pending.PlanId), [new InstallDenied(alias, pending.PlanId, reason)]).ConfigureAwait(true);
            return new InstallOutcome(InstallStatus.Denied, sentence, reason);
        }
        _ = await Wire(alias, ct, sourceCatalog).ConfigureAwait(true);
        await Save(State.CompleteInstall(pending, sourceCatalog.NeedsOf(alias), Context.Time.GetUtcNow()), [new Installed(alias, pending.NeedsHash)]).ConfigureAwait(true);
        return new InstallOutcome(InstallStatus.Installed, sentence, null);
    }

    public Task<string?> Validate(InstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(Check(request).Problem);
    }

    private (string Sentence, string? Problem, SynapseCatalog? Source) Check(InstallRequest request)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var alias = request.Alias;
        var source = alias is not null && catalog.Static.States.ContainsKey(alias) ? catalog.Static : null;
        if (alias is null || source is null)
        {
            return (string.Empty, $"no synapse app '{alias}'", null);
        }
        return (source.NeedsOf(alias).Sentence(), null, source);
    }

    private Task<(string Sentence, string? Problem, SynapseCatalog? Source)> Check(InstallRequest request, CancellationToken ct)
    {
        _ = ct;
        return Task.FromResult(Check(request));
    }

    [On]
    public async Task OnResolved(ConfirmationResolved resolved, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(catalog);
        if (State.FindPendingByPlan(resolved.PlanId) is not { } pending) { return; }
        var outcome = await Context.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain)).Outcome(resolved.PlanId).ConfigureAwait(true);
        if (outcome is null) { return; }
        if (!outcome.Approved)
        {
            var reason = outcome.Outcome == ConfirmationOutcome.Expired ? ConfirmationDenyReason.Expired.ToString() : outcome.Reason.ToString();
            await Save(State.RemovePendingPlan(pending.PlanId), [new InstallDenied(pending.Alias, pending.PlanId, reason)]).ConfigureAwait(true);
            return;
        }
        var alias = pending.Alias;
        var source = catalog.Static.States.ContainsKey(alias) ? catalog.Static : null;
        if (!InstallsHelper.CheckResolved(source, alias, pending.NeedsHash, out var needs, out var denyReason))
        {
            await Save(State.RemovePendingPlan(pending.PlanId), [new InstallDenied(alias, pending.PlanId, denyReason!)]).ConfigureAwait(true);
            return;
        }
        _ = await Wire(alias, ct, source).ConfigureAwait(true);
        await Save(State.CompleteInstall(pending, needs!, Context.Time.GetUtcNow()), [new Installed(alias, pending.NeedsHash)]).ConfigureAwait(true);
    }

    public async Task Rewire(string alias, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alias);
        if (State.FindRecord(alias) is null) { return; }
        var source = catalog.Static.States.ContainsKey(alias) ? catalog.Static : null;
        if (source is not null)
        {
            _ = await Wire(alias, ct, source).ConfigureAwait(true);
        }
    }

    public async Task CancelPending(string alias, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alias);
        var (next, signals) = State.CancelPendingForAlias(alias, "superseded");
        if (signals.Length == 0) { return; }
        await Save(next, signals).ConfigureAwait(true);
    }

    public async Task Retire(string alias, CancellationToken ct)
    {
        _ = ct;
        var (afterPending, signals) = State.CancelPendingForAlias(alias, "retired");
        if (signals.Length > 0)
        {
            await Save(afterPending, signals).ConfigureAwait(true);
        }
        if (State.FindRecord(alias) is null) { return; }
        await Save(State.RemoveRecord(alias), [new Retired(alias)]).ConfigureAwait(true);
    }

    public Task Uninstall(string alias, CancellationToken ct = default) => Retire(alias, ct);

    public async Task BindComponent(ComponentId component, Binding[] bindings, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(component.Value, nameof(component));
        ArgumentNullException.ThrowIfNull(bindings);
        await Save(State.BindComponent(component, bindings, Context.Time.GetUtcNow()), [new ComponentBound(component)]).ConfigureAwait(true);
    }

    [ReadOnlyCall]
    public Task<InstallRecord?> Describe(string alias, CancellationToken ct) => Task.FromResult(State.FindRecord(alias));

    [ReadOnlyCall]
    public Task<IReadOnlyList<InstallRecord>> List(CancellationToken ct) => Task.FromResult(State.Records);

    [ReadOnlyCall]
    public Task<IReadOnlyList<PendingInstall>> Pending(CancellationToken ct) => Task.FromResult(State.Pending);

    protected override Task OnActivate(CancellationToken cancellationToken)
        => Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain));

    private static Task<string?> Wire(string alias, CancellationToken ct, SynapseCatalog? sourceCatalog = null)
    {
        _ = alias;
        _ = ct;
        _ = sourceCatalog;
        return Task.FromResult<string?>(null);
    }
}
