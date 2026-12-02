using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.Aspire.Candidates;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Aspire.Deployment;

// A plain neuron (06-08): reminders through Context.Reminders drive rolling upgrades directly, the retained last DeploymentChanged is the runtime's.
[DigitalBrain.Neurons.Neuron("aspire.deployment")]
internal sealed class DeploymentNeuron(
    IClusterHost host,
    IntoChat.OS.Host.Cluster.IClusterMembershipFeed membership,
    ILogger<DeploymentNeuron> log,
    IOptions<AspireOptions>? options = null)
    : DigitalBrain.Neurons.Neuron<AspireDeploymentState>, IDeployment, IDeploymentDriver
{
    private ICandidates CandidatesSlot => Brain.Get<ICandidates>(ICandidates.Relative);

    private ICandidate CandidatePeer(string sha) => Brain.Get<ICandidate>(ICandidate.Relative(sha));

    private IDeploymentDriver SelfDriver => Brain.Get<IDeploymentDriver>(Id);

    // The state, loaded on activation; a step that moves nothing visible saves it without a signal.
    private AspireDeploymentState Snapshot => State;
    private TimeSpan StepBudget => options?.Value.SiloStepBudget ?? TimeSpan.FromMinutes(2);
    private readonly Guid activation = Guid.NewGuid();
    private IAsyncDisposable? membershipSubscription;
    private long membershipVersion = long.MinValue;

    public Task<DeploymentSnapshot> Read() => Task.FromResult(Describe());

    public async Task<DeploymentSnapshot> Restart(string sha)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha);
        if (Snapshot.Stage == DeploymentStage.Restarting && Snapshot.TargetSha == sha) { return Describe(); }
        if (Snapshot.Stage == DeploymentStage.Steady && Snapshot.CurrentSha == sha) { return Describe(); }
        // Persisted before acting: the silo running this grain may die in RestartSilos.
        var previous = Snapshot.CurrentSha;
        await Save(Snapshot with { Stage = DeploymentStage.Restarting, TargetSha = sha }, Changed(previous, DeploymentStage.Restarting));
        try
        {
            await host.SetLive(sha, CancellationToken.None);
            await host.RestartSilos(CancellationToken.None);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // The silos did not start moving: the live build stays what runs, and the caller learns the restart failed.
            log.LogWarning(error, "Cluster {Deployment} could not restart onto {Target}.", Id.ToString(), sha);
            if (previous.Length > 0) { await host.SetLive(previous, CancellationToken.None); }
            await Save(new AspireDeploymentState { CurrentSha = previous }, Changed(previous, DeploymentStage.Steady));
            throw;
        }
        return Describe();
    }

    private static bool Moving(DeploymentStage stage) => stage is DeploymentStage.Rolling or DeploymentStage.RollingBack;

    // Validates and records the roll, points live.json at sha, and schedules direct roll steps via Context.Reminders.
    public async Task<DeploymentSnapshot> Roll(string sha)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha);
        if (Snapshot.Stage == DeploymentStage.Restarting) { throw new InvalidOperationException($"the cluster is restarting onto {Snapshot.TargetSha}"); }
        if (Snapshot.Stage == DeploymentStage.RollingBack) { throw new InvalidOperationException($"the cluster is rolling back onto {Snapshot.TargetSha}"); }
        if (Snapshot.Stage == DeploymentStage.Rolling && Snapshot.TargetSha != sha) { throw new InvalidOperationException($"the cluster is rolling onto {Snapshot.TargetSha}"); }
        if (Snapshot.Stage == DeploymentStage.Rolling) { return Describe(); }
        if (Snapshot.CurrentSha == sha) { return Describe(); }
        // A roll can only go back to a build that runs; the first move off source is a Restart.
        if (Snapshot.CurrentSha.Length == 0) { throw new InvalidOperationException("the cluster runs no live build to roll back to; restart onto the first one"); }
        var previous = Snapshot.CurrentSha;
        var instances = await host.Instances(CancellationToken.None);
        // The roll ends on the silo running it: a process that is none of the instances could never hand over.
        if (host.Self is not { } self || !instances.Contains(self)) { throw new InvalidOperationException("this process is not a cluster instance"); }
        var ordered = OrderInstances(instances, self);
        await Save(new AspireDeploymentState { CurrentSha = previous, Stage = DeploymentStage.Rolling, TargetSha = sha, PreviousSha = previous, Remaining = ordered },
            Changed(previous, DeploymentStage.Rolling));
        try
        {
            await host.SetLive(sha, CancellationToken.None);
            await Context.Reminders.Start(RollReminder, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Cluster {Deployment} could not start rolling onto {Target}.", Id.ToString(), sha);
            await Guarded(() => Context.Reminders.Stop(RollReminder), "stop roll reminder");
            await Guarded(() => host.SetLive(previous, CancellationToken.None), "point live.json back");
            await Save(new AspireDeploymentState { CurrentSha = previous, Failure = error.Message }, Changed(previous, DeploymentStage.Steady));
            throw;
        }
        return Describe();
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (name != RollReminder)
        {
            return;
        }

        if (!Moving(Snapshot.Stage))
        {
            await StopRollReminderAsync();
            return;
        }

        await StepRollAsync(cancellationToken);
    }

    private async Task StepRollAsync(CancellationToken ct)
    {
        var target = Snapshot.TargetSha;
        if (string.IsNullOrEmpty(target))
        {
            await StopRollReminderAsync();
            return;
        }

        // If waiting on self handover, settle or time out.
        if (Snapshot.Handover is { } handedOver)
        {
            if (host.Self == handedOver && Snapshot.HandoverAt is { } at && host.SelfStarted > at)
            {
                var remaining = Snapshot.Remaining.Where(name => name != handedOver).ToArray();
                await SaveQuietly(Snapshot with { Remaining = remaining, Rolled = [.. Snapshot.Rolled, handedOver], Handover = null, HandoverAt = null });
                if (remaining.Length == 0)
                {
                    await Finish(Snapshot.Failure);
                    await StopRollReminderAsync();
                }
                return;
            }

            if (Snapshot.HandoverAt is { } issuedAt && Context.Time.GetUtcNow() - issuedAt >= StepBudget)
            {
                await HandleRollFailureAsync(handedOver, $"{handedOver} never became ready on {target}: its process did not restart within {StepBudget}", ct);
            }
            return;
        }

        var next = Snapshot.Remaining.FirstOrDefault();
        if (next is null)
        {
            await Finish(Snapshot.Failure);
            await StopRollReminderAsync();
            return;
        }

        try
        {
            await RollInstanceAsync(next, target, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Rolling instance {Instance} failed.", next);
            await HandleRollFailureAsync(next, error.Message, ct);
        }
    }

    private async Task RollInstanceAsync(string name, string target, CancellationToken ct)
    {
        if (await host.CurrentSha(ct) != target)
        {
            await host.SetLive(target, ct);
        }

        var mark = Context.Time.GetUtcNow();
        DateTimeOffset? started = await host.StartedAt(name, ct);
        if (started is null)
        {
            throw new InvalidOperationException($"{name} never became ready on {target}: its start time is unknown");
        }

        if (name == host.Self)
        {
            await SaveQuietly(Snapshot with { Handover = name, HandoverAt = mark });
            await DrainAndRestartAsync(name, target, ct);
            return;
        }

        await DrainAndRestartAsync(name, target, ct);
        await host.WaitInstance(name, mark, StepBudget, ct);
        var restartedAt = await host.StartedAt(name, ct);
        if (restartedAt is not { } s || s <= mark)
        {
            throw new InvalidOperationException($"{name} never became ready on {target}: it did not restart");
        }

        var remaining = Snapshot.Remaining.Where(r => r != name).ToArray();
        var rolled = Snapshot.Rolled.Contains(name) ? Snapshot.Rolled : [.. Snapshot.Rolled, name];
        await SaveQuietly(Snapshot with { Remaining = remaining, Rolled = rolled });

        if (remaining.Length == 0)
        {
            await Finish(Snapshot.Failure);
            await StopRollReminderAsync();
        }
    }

    private async Task DrainAndRestartAsync(string name, string target, CancellationToken ct)
    {
        await host.DrainInstance(name, ct);
        var instances = await host.Instances(ct);
        if (instances.Any(peer => peer != name && AspireCliClusterHost.RoleOf(peer) == AspireCliClusterHost.RoleOf(name)))
        {
            await host.WaitOutOfFront(name, StepBudget, ct);
        }

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(StepBudget);
        try
        {
            await host.RestartInstance(name, bounded.Token);
        }
        catch (OperationCanceledException) when (bounded.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{name} never became ready on {target}: instance {name} did not restart within {StepBudget}");
        }
    }

    private async Task HandleRollFailureAsync(string failedInstance, string reason, CancellationToken ct)
    {
        if (Snapshot.Stage == DeploymentStage.RollingBack)
        {
            log.LogError("Cluster {Deployment}: rolling back failed: {Reason}.", Id.ToString(), reason);
            await Finish($"{Snapshot.Failure}; rolling back: {reason}");
            await StopRollReminderAsync();
            return;
        }

        log.LogWarning("Cluster {Deployment}: {Reason}; rolling back to {Previous}.", Id.ToString(), reason, Snapshot.PreviousSha);
        string[] back = [failedInstance, .. Snapshot.Rolled.Reverse().Where(rolled => rolled != failedInstance)];
        await Save(
            Snapshot with
            {
                Stage = DeploymentStage.RollingBack,
                TargetSha = Snapshot.PreviousSha,
                PreviousSha = Snapshot.TargetSha,
                Remaining = back,
                Rolled = [],
                Handover = null,
                HandoverAt = null,
                FailedInstance = failedInstance,
                Failure = reason,
            },
            Changed(Snapshot.CurrentSha, DeploymentStage.RollingBack));
        try
        {
            await host.SetLive(Snapshot.TargetSha!, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogError(error, "Cluster {Deployment} could not start rolling back.", Id.ToString());
            await Finish($"{reason}; rolling back: {error.Message}");
            await StopRollReminderAsync();
        }
    }

    private static string[] OrderInstances(string[] remaining, string self)
        => [.. remaining.Where(name => name != self), .. remaining.Where(name => name == self).Take(1)];

    private async Task StopRollReminderAsync()
    {
        if ((await Context.Reminders.Names()).Contains(RollReminder))
        {
            await Context.Reminders.Stop(RollReminder);
        }
    }

    private async Task Finish(string? failure)
    {
        var current = Snapshot.TargetSha!;
        var rolledForward = Snapshot.Stage == DeploymentStage.Rolling;
        await Save(new AspireDeploymentState { CurrentSha = current, Failure = failure }, Changed(current, DeploymentStage.Steady));
        if (rolledForward) { await Guarded(() => CandidatePeer(current).Finish(), "finish the promoted candidate"); }
    }

    // Runs on every activation: completes a roll or restart the previous build began, and sweeps container orphans.
    internal const string RollReminder = "aspire.deployment.roll";

    internal async Task Reconcile(CancellationToken ct)
    {
        var current = await host.CurrentSha(ct);
        string? finished = null;
        string? abandoned = null;
        if (Moving(Snapshot.Stage))
        {
            if (Snapshot.Handover is { } handedOver && host.Self == handedOver && Snapshot.HandoverAt is { } at && host.SelfStarted > at)
            {
                var remaining = Snapshot.Remaining.Where(name => name != handedOver).ToArray();
                await SaveQuietly(Snapshot with { Remaining = remaining, Rolled = [.. Snapshot.Rolled, handedOver], Handover = null, HandoverAt = null });
                if (remaining.Length == 0 && current == Snapshot.TargetSha)
                {
                    await Finish(Snapshot.Failure);
                    await StopRollReminderAsync();
                }
            }
            else if (Snapshot is { Remaining.Length: 0, Handover: not null } && current == Snapshot.TargetSha)
            {
                await Finish(Snapshot.Failure);
                await StopRollReminderAsync();
            }
            else if (!(await Context.Reminders.Names()).Contains(RollReminder))
            {
                await Context.Reminders.Start(RollReminder, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5));
            }
        }
        else if (Snapshot.Stage == DeploymentStage.Restarting && current == Snapshot.TargetSha)
        {
            finished = Snapshot.TargetSha;
            await Save(new AspireDeploymentState { CurrentSha = current }, Changed(current, DeploymentStage.Steady));
        }
        else if (Snapshot.Stage == DeploymentStage.Restarting)
        {
            // live.json is written before the silos restart, so a different build means that restart never took.
            log.LogWarning("Cluster {Deployment} restarted towards {Target} but runs {Current}.", Id.ToString(), Snapshot.TargetSha, current);
            abandoned = Snapshot.TargetSha;
            await Save(new AspireDeploymentState { CurrentSha = current }, Changed(current, DeploymentStage.Steady));
        }
        else
        {
            await StopRollReminderAsync();
            if (Snapshot.CurrentSha != current)
            {
                await SaveQuietly(Snapshot with { CurrentSha = current });
            }
        }
        // The candidate whose Promote was cut off by the restart ends here; its container is removed with it.
        if (finished is not null) { await Guarded(() => CandidatePeer(finished).Finish(), "finish the promoted candidate"); }
        if (abandoned is not null)
        {
            await Guarded(() => CandidatePeer(abandoned).Abandon($"the cluster restarted onto {current}, not {abandoned}"), "fail the abandoned promotion");
        }
        await Guarded(CandidatesSlot.Heal, "heal the candidate queue");
        var receiver = SelfDriver;
        membershipSubscription = membership.Subscribe(snapshot => receiver.MembershipChanged(activation, snapshot));
        try { await MembershipChanged(activation, membership.Current); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Cluster {Deployment} could not read its initial membership.", Id.ToString());
            await MembershipChanged(activation, null);
        }
    }

    private async Task Guarded(Func<Task> work, string what)
    {
        try { await work(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Cluster {Deployment} could not {Work}.", Id.ToString(), what);
        }
    }

    // The last silos this activation read and the last DeploymentChanged it published; both are rebuilt by the initial
    // membership snapshot after an activation, which publishes once.
    private SiloState[] silos = [];
    private DeploymentChanged? last;

    private DeploymentChanged Changed(string sha, DeploymentStage stage) => new(stage.ToString(), sha, silos);

    // What was published is what committed: a refused write publishes nothing.
    private async Task SaveQuietly(AspireDeploymentState next)
    {
        await Store(next);
    }

    private async Task Save(AspireDeploymentState next, DeploymentChanged changed)
    {
        await base.Save(next, changed);
        last = changed;
    }

    // Membership enters on the grain scheduler only when Orleans reports a change.
    // An old callback queued during deactivation cannot overwrite the next activation.
    public async Task MembershipChanged(Guid expectedActivation, IntoChat.OS.Host.Cluster.ClusterSnapshot? membershipSnapshot)
    {
        if (expectedActivation != activation) { return; }
        if (membershipSnapshot is not null && membershipSnapshot.Version < membershipVersion) { return; }
        SiloState[] read = [.. (membershipSnapshot?.Silos ?? []).OrderBy(silo => silo.Name, StringComparer.Ordinal)
            .Select(silo => new SiloState(silo.Name, silo.Sha, silo.Status, ""))];
        var next = new DeploymentChanged(Snapshot.Stage.ToString(), Snapshot.CurrentSha, read);
        if (last is { } previous && previous.Stage == next.Stage && previous.Sha == next.Sha && previous.Silos.SequenceEqual(next.Silos))
        {
            if (membershipSnapshot is not null) { membershipVersion = membershipSnapshot.Version; }
            return;
        }
        // Journaled with the unchanged state, so the brain's log holds the last DeploymentChanged for a later reader (06-08).
        await base.Save(State, [next]);
        silos = read;
        last = next;
        if (membershipSnapshot is not null) { membershipVersion = membershipSnapshot.Version; }
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await Reconcile(cancellationToken);
    }

    protected override async Task OnDeactivate(DigitalBrain.Neurons.DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (membershipSubscription is not null) { await membershipSubscription.DisposeAsync(); }
    }

    private DeploymentSnapshot Describe() => new(Snapshot.CurrentSha, Snapshot.Stage, Snapshot.TargetSha, Snapshot.Remaining, Snapshot.Failure);
}
