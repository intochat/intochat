using DigitalBrain.Rules;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Units;

[Neuron("synapse.deployment")]
public sealed class UnitDeployment(LiveBindings? live = null) : Neuron<DeploymentState>, IUnitDeployment
{
    private string SourceKey => Id.Key;
    private IInstalls Installs => Context.Get<IInstalls>(new NeuronId(Id.Brain, "synapse.installs", "default"));
    private ISources Sources => Context.Get<ISources>(new NeuronId(Id.Brain, "synapse.sources", "default"));

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await Context.Wires.EnsureBrainWide(typeof(Installed), typeof(InstallDenied)).ConfigureAwait(true);
        if (State.ReadyToPromote) { await Promote(State, cancellationToken).ConfigureAwait(true); }
    }

    public async Task<DeployOutcome> Propose(
        StoredBuild build, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(bindings);
        if (State.Live is { } liveBuild && liveBuild.Ref == build.Ref)
        {
            return await DeploymentValidator.RebindAsync(Installs, build, bindings, ct).ConfigureAwait(true);
        }
        if (await Sources.Claim(SourceKey, build.Aliases, ct).ConfigureAwait(true) is { } conflict)
        {
            return DeployOutcome.Refused(build.Ref.Hash, new Dictionary<string, InstallOutcome>(), new DeploymentRefusals.AliasOwned(conflict.Alias, conflict.Owner));
        }
        if (State.Staged is not null) { await Supersede("superseded", ct).ConfigureAwait(true); }
        var needsDiff = await DeploymentValidator.FindNeedsDiffAsync(State, build, Installs, ct).ConfigureAwait(true);
        await Save(State.Propose(build, needsDiff), [new Staged(SourceKey, build.Ref.Hash)]).ConfigureAwait(true);
        var installOutcomes = await InstallAliasesAsync(build, bindings, ct).ConfigureAwait(true);
        return await SettleProposalAsync(build, needsDiff, installOutcomes, ct).ConfigureAwait(true);
    }

    private async Task<Dictionary<string, InstallOutcome>> InstallAliasesAsync(
        StoredBuild build, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings, CancellationToken ct)
    {
        var installOutcomes = new Dictionary<string, InstallOutcome>(StringComparer.Ordinal);
        try
        {
            foreach (var alias in build.Aliases)
            {
                var aliasBindings = bindings.TryGetValue(alias, out var b) ? b : new Dictionary<string, string>();
                installOutcomes[alias] = await Installs.Install(new InstallRequest(alias, aliasBindings), ct).ConfigureAwait(true);
            }
            return installOutcomes;
        }
        catch (Exception)
        {
            await Supersede("install failed", ct).ConfigureAwait(true);
            throw;
        }
    }

    private async Task<DeployOutcome> SettleProposalAsync(
        StoredBuild build, List<string> needsDiff, Dictionary<string, InstallOutcome> installOutcomes, CancellationToken ct)
    {
        var refused = installOutcomes.FirstOrDefault(kvp => kvp.Value.Status is InstallStatus.Refused or InstallStatus.Denied);
        if (refused.Key is not null)
        {
            await Supersede(refused.Value.Reason ?? "install refused", ct).ConfigureAwait(true);
            return DeployOutcome.Refused(build.Ref.Hash, installOutcomes, new DeploymentRefusals.InstallRefused(refused.Key, refused.Value.Reason));
        }
        var asked = State.Asked(DeploymentValidator.CollectPendingPlans(needsDiff, installOutcomes));
        if (asked.Staged is null)
        {
            return State.Live is { } promoted && promoted.Ref == build.Ref
                ? new DeployOutcome(DeployStatus.Deployed, build.Ref.Hash, [], installOutcomes, null)
                : DeployOutcome.Refused(build.Ref.Hash, installOutcomes, new DeploymentRefusals.Superseded());
        }
        if (asked.ReadyToPromote)
        {
            await Promote(asked, ct).ConfigureAwait(true);
            return new DeployOutcome(DeployStatus.Deployed, build.Ref.Hash, [], installOutcomes, null);
        }
        await Save(asked, [new StageChanged(SourceKey, build.Ref.Hash, [.. asked.Staged!.Waiting.Keys])]).ConfigureAwait(true);
        return new DeployOutcome(DeployStatus.Staged, build.Ref.Hash, [], installOutcomes, null);
    }

    [On]
    public async Task OnInstalled(Installed installed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(installed);
        if (State.Staged is null) { return; }
        if (await Moved("deploy.approve", State.Approve(installed.Alias, installed.NeedsHash)).ConfigureAwait(true) is not { } next) { return; }
        if (next.ReadyToPromote) { await Promote(next, ct).ConfigureAwait(true); }
        else { await Save(next, [new StageChanged(SourceKey, next.Staged!.Build.Ref.Hash, [.. next.Staged.Waiting.Keys])]).ConfigureAwait(true); }
    }

    [On]
    public async Task OnDenied(InstallDenied denied, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(denied);
        if (State.Staged is null) { return; }
        if (await Moved("deploy.deny", State.Deny(denied.Alias, denied.PlanId)).ConfigureAwait(true) is null) { return; }
        await Supersede(denied.Reason, ct).ConfigureAwait(true);
    }

    private async Task<DeploymentState?> Moved(string operation, Outcome<DeploymentState> outcome)
    {
        switch (outcome)
        {
            case Transition<DeploymentState> moved: return moved.Next;
            case DeploymentRefusals.NotWaiting: return null;
            case Refusal refusal: await PublishEphemeral(refusal.ToRejected(operation)).ConfigureAwait(true); return null;
            default: throw new InvalidOperationException($"{operation}: an outcome with no case.");
        }
    }

    private async Task Promote(DeploymentState approved, CancellationToken ct)
    {
        var build = approved.Staged!.Build;
        var dropped = (State.Live?.Aliases ?? []).Except(build.Aliases, StringComparer.Ordinal).ToList();
        foreach (var alias in dropped) { await Installs.Retire(alias, ct).ConfigureAwait(true); }
        if (await Moved("deploy.promote", approved.Promote(Context.Time.GetUtcNow())).ConfigureAwait(true) is not { } nextState) { return; }
        await Save(nextState, [new Deployed(SourceKey, build.Ref.Hash, build.Aliases)]).ConfigureAwait(true);
        (live ?? Seat.Services.GetService(typeof(LiveBindings)) as LiveBindings)?.Set(Id.Brain, build.Ref);
        foreach (var alias in build.Aliases) { await Installs.Rewire(alias, ct).ConfigureAwait(true); }
        if (dropped.Count > 0) { await Sources.Release(SourceKey, dropped, ct).ConfigureAwait(true); }
    }

    private async Task Supersede(string reason, CancellationToken ct)
    {
        if (State.Staged is not { } staged) { return; }
        foreach (var alias in staged.Build.Aliases) { await Installs.CancelPending(alias, ct).ConfigureAwait(true); }
        await Save(State.Supersede(), [new StageDropped(SourceKey, staged.Build.Ref.Hash, reason)]).ConfigureAwait(true);
    }

    [ReadOnlyCall]
    public Task<BuildRef?> Ref(UnitView view, CancellationToken ct = default) => Task.FromResult(State.Ref(view));

    [ReadOnlyCall]
    public Task<StoredBuild?> Build(string hash, CancellationToken ct = default)
    {
        if (State.Live is { } liveBuild && string.Equals(liveBuild.Ref.Hash, hash, StringComparison.Ordinal)) { return Task.FromResult<StoredBuild?>(liveBuild); }
        if (State.Staged is { } staged && string.Equals(staged.Build.Ref.Hash, hash, StringComparison.Ordinal)) { return Task.FromResult<StoredBuild?>(staged.Build); }
        return Task.FromResult<StoredBuild?>(null);
    }

    public async Task<string?> MarkStale(string currentContractAbiHash, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(currentContractAbiHash);
        if (State.MarkStale(currentContractAbiHash) is not { } stale) { return null; }
        if (!ReferenceEquals(stale.State, State)) { await Save(stale.State, [new BuildRefused(SourceKey, State.Live!.Ref.Hash, stale.Reason)]).ConfigureAwait(true); }
        return stale.Reason;
    }

    [ReadOnlyCall]
    public Task<UnitSourceView?> Source(CancellationToken ct = default)
    {
        if (State.Live is not { } liveBuild) { return Task.FromResult<UnitSourceView?>(null); }
        return Task.FromResult<UnitSourceView?>(new UnitSourceView(SourceKey, liveBuild.Ref.Hash, liveBuild.Files, liveBuild.Icon, liveBuild.Aliases, State.At, liveBuild.RebuildReason));
    }

    [OneWayCall]
    public Task Refuse(string hash, string reason, CancellationToken ct = default)
    {
        var next = State.Refuse(hash, reason);
        if (ReferenceEquals(next, State)) { return Task.CompletedTask; }
        var signal = State.Staged is not null && string.Equals(State.Staged.Build.Ref.Hash, hash, StringComparison.Ordinal)
            ? (Signal)new StageDropped(SourceKey, hash, reason) : new BuildRefused(SourceKey, hash, reason);
        return Save(next, [signal]);
    }

    public async Task Retire(CancellationToken ct = default)
    {
        if (State.Live is null && State.Staged is null) { return; }
        var aliases = State.Live?.Aliases ?? [];
        if (State.Staged is { } staged) { foreach (var alias in staged.Build.Aliases) { await Installs.CancelPending(alias, ct).ConfigureAwait(true); } }
        foreach (var alias in aliases) { await Installs.Retire(alias, ct).ConfigureAwait(true); }
        (live ?? Seat.Services.GetService(typeof(LiveBindings)) as LiveBindings)?.Retire(Id.Brain, SourceKey);
        await Save(State.Retire(), [new Undeployed(SourceKey)]).ConfigureAwait(true);
        if (aliases.Count > 0) { await Sources.Release(SourceKey, aliases, ct).ConfigureAwait(true); }
    }
}
