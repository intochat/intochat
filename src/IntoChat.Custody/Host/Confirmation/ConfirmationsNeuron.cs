using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Rules;

namespace IntoChat.Confirmation;

[Neuron("runtime.confirmations")]
public sealed class ConfirmationsNeuron(ConfirmationPolicies? policies = null)
    : Neuron<ConfirmationState>, IConfirmationRequests, IConfirmationInbox
{
    public const string NeuronType = "runtime.confirmations";

    private ConfirmationPolicy Policy =>
        policies?.For(Id.Brain.Value) ?? ConfirmationPolicy.DestructiveOnly;

    public async Task<ConfirmationResult?> Request(ConfirmationPlan plan)
    {
        var now = Context.Time.GetUtcNow();
        var caller = RequireCaller();
        var raisedBy = caller.Via?.ToString() ?? caller.Actor.ToString();

        return State.Request(plan, Answerer.PrincipalOf(caller), raisedBy, Policy, now) switch
        {
            Transition<ConfirmationState> requested => await CommitAndKnown(requested, plan.Id, now).ConfigureAwait(true),
            ConfirmationRefusals.AlreadyAsked => State.Known(plan.Id, now),
            Refusal refusal => throw new InvalidOperationException(refusal.Message),
            _ => throw new InvalidOperationException("confirmation.request: an outcome with no case.")
        };
    }

    public Task<ConfirmationResult?> Outcome(string planId)
        => Task.FromResult(State.Known(planId, Context.Time.GetUtcNow()));

    public Task<ConfirmationInbox> Read()
    {
        RequireOwnBrain();
        return Task.FromResult(new ConfirmationInbox(State.Revision, State.Pending(Context.Time.GetUtcNow())));
    }

    public async Task Withdraw(string planId)
    {
        var caller = RequireOwnBrain();
        var answerer = Answerer.Of(caller, Id.Brain);
        var raisedBy = caller.Via?.ToString() ?? caller.Actor.ToString();

        switch (State.Withdraw(planId, answerer, raisedBy, Context.Time.GetUtcNow()))
        {
            case Transition<ConfirmationState> withdrawn:
                await Save(withdrawn.Next, withdrawn.Signals).ConfigureAwait(true);
                break;
            case ConfirmationRefusals.NotRaiser refusal:
                throw new UnauthorizedAccessException(refusal.Message);
        }
    }

    public Task Resolve(string planId, bool approve)
        => AnswerAsync(answerer => State.Answer(planId, approve, answerer, Context.Time.GetUtcNow()));

    public Task ResolveOption(string planId, int optionIndex)
        => AnswerAsync(answerer => State.AnswerOption(planId, optionIndex, answerer, Context.Time.GetUtcNow()));

    private async Task AnswerAsync(Func<Answerer, Outcome<ConfirmationState>> decide)
    {
        var answerer = RequireOwnerAnswerer();
        switch (decide(answerer))
        {
            case Transition<ConfirmationState> answered:
                await Save(answered.Next, answered.Signals).ConfigureAwait(true);
                break;
            case ConfirmationRefusals.PersonOnly refusal:
                throw new UnauthorizedAccessException(refusal.Message);
            case Refusal refusal:
                await PublishEphemeral(refusal.ToRejected("confirmation.answer")).ConfigureAwait(true);
                break;
        }
    }

    private async Task<ConfirmationResult?> CommitAndKnown(Transition<ConfirmationState> transition, string planId, DateTimeOffset now)
    {
        await Save(transition.Next, transition.Signals).ConfigureAwait(true);
        return State.Known(planId, now);
    }

    private Caller RequireOwnBrain()
        => RequireSameBrain(() => new UnauthorizedAccessException("This confirmation belongs to another brain; a call with no caller is refused."));

    private Answerer RequireOwnerAnswerer()
    {
        var caller = RequireOwnBrain();
        var ownerHere = caller is { Actor: Actor.Person { Principal: { Length: > 0 } principal }, Conversation: null }
            && !Capabilities.AppPrincipal.IsApp(principal)
            && caller.Brain == Id.Brain && !caller.RemoteVerified && caller.IsOwnerPresent;

        if (caller.Actor is Actor.Person && !ownerHere)
        {
            throw new UnauthorizedAccessException("Only the brain's owner, in person, answers its questions.");
        }
        return ownerHere && caller.Actor is Actor.Person person ? Answerer.Person(person.Principal) : Answerer.Of(caller, Id.Brain);
    }
}
