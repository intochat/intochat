using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.UI;

namespace DigitalBrain.Testing;

public sealed partial class TestConfirmations : IConfirmationRequests, IConfirmationInbox
{
    private readonly Lock _gate = new();
    private readonly TestOS _os;
    private readonly List<ConfirmationRequested> _osRequested = [];
    private readonly List<ConfirmationRequested> _osWaiting = [];
    private readonly Dictionary<string, BrainId> _osPlanBrains = new(StringComparer.Ordinal);
    private readonly Dictionary<BrainId, long> _syncedSeq = [];
    private readonly List<ConfirmationResolved> _audit = [];
    private readonly ApprovalWaiters _waiters = new();
    private bool _approveAll;

    internal TestConfirmations(TestOS os)
    {
        ArgumentNullException.ThrowIfNull(os);
        _os = os;
        SubscribeListeners(os);
    }

    public ConfirmationPolicy Policy { get; set; } = ConfirmationPolicy.DestructiveOnly;

    public ConfirmationPrincipal Current { get; set; } = ConfirmationPrincipal.Person("person");

    public IReadOnlyList<ConfirmationRequested> Requested
    {
        get
        {
            lock (_gate) { SyncFromJournals(); return [.. _osRequested]; }
        }
    }

    public IReadOnlyList<ConfirmationRequested> Waiting
    {
        get
        {
            lock (_gate) { SyncFromJournals(); return [.. _osWaiting]; }
        }
    }

    public IReadOnlyList<ConfirmationResolved> Audit
    {
        get
        {
            lock (_gate) { SyncFromJournals(); return [.. _audit]; }
        }
    }

    public void ApproveAll() => Volatile.Write(ref _approveAll, true);

    public Task Approve(string planId) => Resolve(planId, approve: true, Current);

    public Task Deny(string planId) => Resolve(planId, approve: false, Current);

    public Task ChooseOption(string planId, int optionIndex) => ResolveOption(planId, optionIndex, Current);

    public async Task ResolveOption(string planId, int optionIndex, ConfirmationPrincipal approver)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ArgumentNullException.ThrowIfNull(approver);
        if (TryFindPlanBrain(planId) is { } targetBrain)
        {
            await ResolveOptionInBrain(targetBrain, planId, optionIndex, approver).ConfigureAwait(false);
            return;
        }
        foreach (var brain in _os.AllBrains)
        {
            await ResolveOptionInBrain(brain, planId, optionIndex, approver).ConfigureAwait(false);
        }
    }

    public Task Click(ApprovalCardNode card, bool approve = true)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Resolve is not { } resolve) { throw new InvalidOperationException($"The approval '{card.Key}' cannot be resolved by its viewer."); }
        return Resolve(resolve.PlanId, approve, Current);
    }

    public async Task Resolve(string planId, bool approve, ConfirmationPrincipal approver)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ArgumentNullException.ThrowIfNull(approver);
        if (TryFindPlanBrain(planId) is { } targetBrain)
        {
            await ResolveInBrain(targetBrain, planId, approve, approver).ConfigureAwait(false);
            return;
        }
        foreach (var brain in _os.AllBrains)
        {
            await ResolveInBrain(brain, planId, approve, approver).ConfigureAwait(false);
        }
    }

    public Task<ConfirmationResult?> Request(ConfirmationPlan plan)
    {
        var brains = _os.AllBrains;
        var brain = brains.Count > 0 ? brains[0] : new BrainId("default");
        using var _ = _os.Edge.Enter(CallerFor(Current, brain));
        return _os.Get<IConfirmationRequests>(IConfirmationRequests.Of(brain)).Request(plan);
    }

    public async Task<ConfirmationResult?> Outcome(string planId)
    {
        if (TryFindPlanBrain(planId) is { } targetBrain)
        {
            using var _ = _os.Edge.Enter(CallerFor(Current, targetBrain));
            return await _os.Get<IConfirmationRequests>(IConfirmationRequests.Of(targetBrain)).Outcome(planId).ConfigureAwait(false);
        }
        foreach (var brain in _os.AllBrains)
        {
            using var _ = _os.Edge.Enter(CallerFor(Current, brain));
            var found = await _os.Get<IConfirmationRequests>(IConfirmationRequests.Of(brain)).Outcome(planId).ConfigureAwait(false);
            if (found is not null) { return found; }
        }
        return null;
    }

    public async Task Withdraw(string planId)
    {
        if (TryFindPlanBrain(planId) is { } targetBrain)
        {
            using var _ = _os.Edge.Enter(CallerFor(Current, targetBrain));
            await _os.Get<IConfirmationRequests>(IConfirmationRequests.Of(targetBrain)).Withdraw(planId).ConfigureAwait(false);
            return;
        }
        foreach (var brain in _os.AllBrains)
        {
            using var _ = _os.Edge.Enter(CallerFor(Current, brain));
            await _os.Get<IConfirmationRequests>(IConfirmationRequests.Of(brain)).Withdraw(planId).ConfigureAwait(false);
        }
    }

    public async Task<ConfirmationInbox> Read()
    {
        var pending = new List<ConfirmationRequested>();
        long revision = 0;
        foreach (var brain in _os.AllBrains)
        {
            using var _ = _os.Edge.Enter(CallerFor(Current, brain));
            var inbox = await _os.Get<IConfirmationInbox>(IConfirmationRequests.Of(brain)).Read().ConfigureAwait(false);
            revision += inbox.Revision;
            pending.AddRange(inbox.Pending);
        }
        return new ConfirmationInbox(revision, [.. pending]);
    }

    Task IConfirmationInbox.Resolve(string planId, bool approve) => Resolve(planId, approve, Current);

    Task IConfirmationInbox.ResolveOption(string planId, int optionIndex) => ResolveOption(planId, optionIndex, Current);

    internal IConfirmations ForNeuron(NeuronId owner) => new NeuronBackedConfirmations(this, _os, owner);

    private void SubscribeListeners(TestOS os)
    {
        _ = os.Listeners.Listen<ConfirmationRequested>("testos.confirmations.requested", async (publisher, signal, _) =>
        {
            if (publisher.Type != ConfirmationsNeuron.NeuronType) { return; }
            lock (_gate) { SyncFromJournals(); }
            if (Volatile.Read(ref _approveAll))
            {
                await ResolveInBrain(publisher.Brain, signal.PlanId, approve: true, Current).ConfigureAwait(false);
            }
        });

        _ = os.Listeners.Listen<ConfirmationResolved>("testos.confirmations.resolved", (publisher, signal, _) =>
        {
            if (publisher.Type != ConfirmationsNeuron.NeuronType) { return Task.CompletedTask; }
            lock (_gate) { SyncFromJournals(); }
            _waiters.Complete(signal.PlanId, new ConfirmationResult(signal.PlanId, signal.Outcome, signal.Reason, signal.Skipped)
            {
                Approver = signal.Approver,
                SelectedOptionIndex = signal.SelectedOptionIndex,
                SelectedOption = signal.SelectedOption,
            });
            return Task.CompletedTask;
        });
    }

    private BrainId? TryFindPlanBrain(string planId)
    {
        lock (_gate)
        {
            SyncFromJournals();
            return _osPlanBrains.TryGetValue(planId, out var brain) ? brain : null;
        }
    }

    private void SyncFromJournals()
    {
        foreach (var brain in _os.AllBrains)
        {
            var last = _syncedSeq.GetValueOrDefault(brain, 0L);
            foreach (var entry in _os.Journal(brain).Signals(IConfirmationRequests.Of(brain)))
            {
                if (entry.Sequence <= last) { continue; }
                last = entry.Sequence;
                ApplyJournalSignal(brain, entry);
            }
            _syncedSeq[brain] = last;
        }
    }

    private void ApplyJournalSignal(BrainId brain, JournaledSignal entry)
    {
        switch (entry.Signal)
        {
            case ConfirmationRequested req:
                _osPlanBrains[req.PlanId] = brain;
                _osRequested.Add(req);
                if (_osWaiting.All(w => w.PlanId != req.PlanId)) { _osWaiting.Add(req); }
                break;
            case ConfirmationResolved res:
                _osPlanBrains[res.PlanId] = brain;
                _osWaiting.RemoveAll(w => w.PlanId == res.PlanId);
                _audit.Add(res);
                break;
        }
    }

    private async Task ResolveInBrain(BrainId brain, string planId, bool approve, ConfirmationPrincipal approver)
    {
        using var _ = _os.Edge.Enter(CallerFor(approver, brain));
        await _os.Get<IConfirmationInbox>(IConfirmationRequests.Of(brain)).Resolve(planId, approve).ConfigureAwait(false);
    }

    private async Task ResolveOptionInBrain(BrainId brain, string planId, int optionIndex, ConfirmationPrincipal approver)
    {
        using var _ = _os.Edge.Enter(CallerFor(approver, brain));
        await _os.Get<IConfirmationInbox>(IConfirmationRequests.Of(brain)).ResolveOption(planId, optionIndex).ConfigureAwait(false);
    }

    private Caller CallerFor(ConfirmationPrincipal principal, BrainId brain) => principal.Kind switch
    {
        PrincipalKind.Person => _os.Edge.Stand(_os.Edge.Person(principal.Id, principal.Id, brain), Standing.Owner),
        PrincipalKind.App => _os.Edge.App(principal.Id, new Actor.Person("owner", "owner"), brain),
        _ => _os.Edge.Agent(new Actor.Person(principal.Id, principal.Id), brain),
    };
}
