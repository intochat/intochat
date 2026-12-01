using DigitalBrain.Rules;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Confirmation;

/// <summary>
/// Core confirmations neuron. Hosts the confirmation state machine and inbox for a brain.
/// </summary>
[Neuron("runtime.confirmations")]
public sealed class ConfirmationsNeuron : Neuron<ConfirmationState>, IConfirmationRequests, IConfirmationInbox
{
    public const string NeuronType = "runtime.confirmations";
    private const string ExpiryReminder = "confirmation-expiry";
    private static readonly TimeSpan ExpiryPeriod = TimeSpan.FromMinutes(1);

    private TimeProvider Clock => Context.Time;

    private ConfirmationPolicy Policy =>
        (Seat.Services.GetService(typeof(ConfirmationPolicies)) as ConfirmationPolicies)?.For(Id.Brain.Value)
        ?? ConfirmationPolicy.DestructiveOnly;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (Id.Key != IConfirmations.ConfirmationsNeuronKey)
        {
            throw new InvalidOperationException("A confirmation inbox has the key confirmations.");
        }
        await Expire().ConfigureAwait(true);
        await ScheduleAsync().ConfigureAwait(true);
    }

    public async Task<ConfirmationResult?> Request(ConfirmationPlan plan)
    {
        await Expire().ConfigureAwait(true);
        var caller = RequireCaller();
        var raisedBy = caller.Via?.ToString() ?? caller.Actor.ToString();
        var requester = Answerer.PrincipalOf(caller);

        switch (State.Request(plan, requester, raisedBy, Policy, Clock.GetUtcNow()))
        {
            case Transition<ConfirmationState> requested:
                await Commit(requested).ConfigureAwait(true);
                return State.Known(plan.Id);
            case ConfirmationRefusals.AlreadyAsked:
                return State.Known(plan.Id);
            case Refusal refusal:
                throw new InvalidOperationException(refusal.Message);
            default:
                throw new InvalidOperationException("confirmation.request: an outcome with no case.");
        }
    }

    public async Task<ConfirmationResult?> Outcome(string planId)
    {
        await Expire().ConfigureAwait(true);
        return State.Known(planId);
    }

    public async Task Withdraw(string planId)
    {
        var caller = RequireOwnBrainCaller();
        var answerer = Answerer.Of(caller, Id.Brain);
        var raisedBy = caller.Via?.ToString() ?? caller.Actor.ToString();
        await Expire().ConfigureAwait(true);
        if (State.Entries.FirstOrDefault(e => e.Request.PlanId == planId && e.Result is null) is { } open
            && !answerer.IsPerson
            && !string.Equals(open.RaisedBy, raisedBy, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only who raised this question withdraws it.");
        }
        if (State.Withdraw(planId, Clock.GetUtcNow()).Value is Transition<ConfirmationState> withdrawn)
        {
            await Commit(withdrawn).ConfigureAwait(true);
        }
    }

    public async Task<ConfirmationInbox> Read()
    {
        RequireOwnBrainCaller();
        await Expire().ConfigureAwait(true);
        return new(State.Revision, [.. State.Entries.Where(e => e.Result is null).Select(e => e.Request)]);
    }

    public async Task Resolve(string planId, bool approve)
    {
        var answerer = AnswererOf(RequireAnswerer());
        await Expire().ConfigureAwait(true);
        switch (State.Answer(planId, approve, answerer, Clock.GetUtcNow()))
        {
            case Transition<ConfirmationState> answered:
                await Commit(answered).ConfigureAwait(true);
                break;
            case ConfirmationRefusals.PersonOnly refusal:
                throw new UnauthorizedAccessException(refusal.Message);
            case Refusal refusal:
                await PublishEphemeral(refusal.ToRejected("confirmation.answer")).ConfigureAwait(true);
                break;
        }
    }

    public async Task ResolveOption(string planId, int optionIndex)
    {
        var answerer = AnswererOf(RequireAnswerer());
        await Expire().ConfigureAwait(true);
        switch (State.AnswerOption(planId, optionIndex, answerer, Clock.GetUtcNow()))
        {
            case Transition<ConfirmationState> answered:
                await Commit(answered).ConfigureAwait(true);
                break;
            case ConfirmationRefusals.PersonOnly refusal:
                throw new UnauthorizedAccessException(refusal.Message);
            case Refusal refusal:
                await PublishEphemeral(refusal.ToRejected("confirmation.answer")).ConfigureAwait(true);
                break;
        }
    }

    // Answering a question is the brain's owner's act, present in this brain (owner ruling, item 906): in person, or through a
    // declared owner surface (a screen such as Creator or Settings whose button the owner pressed). A person who is not that (a
    // member it was shared with, a relayed, delegated or remote person, a reaction, another brain's person) is refused outright;
    // an agent or an app may still answer, which only ever denies (Answerer.IsPerson is false for them).
    private Access.Caller RequireAnswerer()
    {
        var caller = RequireOwnBrainCaller();
        if (caller.Actor is Access.Actor.Person && !IsOwnerHere(caller))
        {
            throw new UnauthorizedAccessException("Only the brain's owner, in person, answers its questions.");
        }
        return caller;
    }

    // The owner present in this brain, acting for themselves: a signed-in person (not an app principal), outside any model conversation
    // (an agent's turn carries one: an owner-standing caller in a conversation would let an agent self-approve), not sent by another
    // brain, whose standing is Owner and whose agency is Direct or a declared owner surface of this brain (Caller.IsOwnerPresent).
    private bool IsOwnerHere(Access.Caller caller)
        => caller is { Actor: Access.Actor.Person { Principal: { Length: > 0 } principal }, Conversation: null }
            && !Capabilities.AppPrincipal.IsApp(principal)
            && caller.Brain == Id.Brain && !caller.RemoteVerified && caller.IsOwnerPresent;

    // The owner present answers as the person (through an owner surface too); anyone else as Answerer.Of says.
    private Answerer AnswererOf(Access.Caller caller)
        => IsOwnerHere(caller) && caller.Actor is Access.Actor.Person person ? Answerer.Person(person.Principal) : Answerer.Of(caller, Id.Brain);

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (name != ExpiryReminder) { return; }
        await Expire().ConfigureAwait(true);
        await ScheduleAsync().ConfigureAwait(true);
    }

    private async Task Expire()
    {
        var now = Clock.GetUtcNow();
        foreach (var entry in State.Entries.Where(e => e.Result is null && e.Request.ExpiresAt <= now).ToArray())
        {
            if (State.Expire(entry.Request.PlanId, now).Value is Transition<ConfirmationState> expired)
            {
                await Commit(expired).ConfigureAwait(true);
            }
        }
    }

    private async Task Commit(Transition<ConfirmationState> transition)
    {
        await Save(transition.Next, transition.Signals).ConfigureAwait(true);
        await ScheduleAsync().ConfigureAwait(true);
    }

    private async Task ScheduleAsync()
    {
        var pending = State.Entries.Where(e => e.Result is null).ToArray();
        if (pending.Length == 0)
        {
            await Context.Reminders.Stop(ExpiryReminder).ConfigureAwait(true);
            return;
        }
        var due = pending.Min(e => e.Request.ExpiresAt) - Clock.GetUtcNow();
        await Context.Reminders.Start(
            ExpiryReminder,
            due > TimeSpan.Zero ? due : TimeSpan.FromMilliseconds(1),
            ExpiryPeriod).ConfigureAwait(true);
    }

    private Caller RequireOwnBrainCaller()
        => RequireSameBrain(() => new UnauthorizedAccessException("This confirmation belongs to another brain; a call with no caller is refused."));
}
