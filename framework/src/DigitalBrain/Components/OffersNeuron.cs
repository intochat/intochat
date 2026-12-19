using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Units;

public sealed record OffersState(Offer[] Offers)
{
    public OffersState() : this([]) { }
}

[Signal("component.offer-changed")]
public sealed record OfferChanged(NeuronId? Resource, string To, Role? Role) : Signal;

[Neuron("component.offers")]
public sealed class OffersNeuron(IFriendCheck? friends = null) : Neuron<OffersState>, IOffers
{
    public async Task Offer(NeuronId resource, string to, Role role, CancellationToken ct = default)
    {
        RequireAuthorizedMutator();
        ArgumentException.ThrowIfNullOrWhiteSpace(to);

        if (resource.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException(
                $"Cannot offer resource '{resource}' belonging to brain '{resource.Brain.Value}' from brain '{Id.Brain.Value}'.");
        }

        if (friends is not null && !await friends.IsFriend(Id.Brain, to, ct).ConfigureAwait(true))
        {
            throw new UnauthorizedAccessException($"Cannot offer '{resource}' to '{to}': not a confirmed friend.");
        }

        var current = State.Offers ?? [];
        var next = current
            .Where(o => !(o.Resource == resource && string.Equals(o.To, to, StringComparison.Ordinal)))
            .Append(new Offer(resource, to, role))
            .ToArray();
        await Save(new OffersState(next), new OfferChanged(resource, to, role)).ConfigureAwait(true);
    }

    public async Task Revoke(NeuronId resource, string to, CancellationToken ct = default)
    {
        RequireAuthorizedMutator();
        ArgumentException.ThrowIfNullOrWhiteSpace(to);

        var current = State.Offers ?? [];
        var next = current
            .Where(o => !(o.Resource == resource && string.Equals(o.To, to, StringComparison.Ordinal)))
            .ToArray();
        if (next.Length == current.Length) { return; }

        await Save(new OffersState(next), new OfferChanged(resource, to, null)).ConfigureAwait(true);
    }

    public async Task RevokeAll(string to, CancellationToken ct = default)
    {
        RequireAuthorizedMutator();
        ArgumentException.ThrowIfNullOrWhiteSpace(to);

        var current = State.Offers ?? [];
        var next = current
            .Where(o => !string.Equals(o.To, to, StringComparison.Ordinal))
            .ToArray();
        if (next.Length == current.Length) { return; }

        await Save(new OffersState(next), new OfferChanged(null, to, null)).ConfigureAwait(true);
    }

    [ReadOnlyCall]
    public Task<Offer[]> List(CancellationToken ct = default)
    {
        RequireOwner();
        return Task.FromResult((State.Offers ?? []).ToArray());
    }

    [ReadOnlyCall]
    public Task<Role?> RoleOf(NeuronId resource, string account, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        var match = (State.Offers ?? []).FirstOrDefault(o =>
            o.Resource == resource && string.Equals(o.To, account, StringComparison.Ordinal));
        return Task.FromResult<Role?>(match?.Role);
    }

    private void RequireOwner()
        => RequireSameBrain(() => new UnauthorizedAccessException($"Only brain '{Id.Brain.Value}' may manage its offers."));

    private void RequireAuthorizedMutator()
    {
        RequireOwner();
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("Offer mutations require an authenticated caller.");
        if (caller.Actor is Actor.Kernel or Actor.Module or Actor.Scheduler) { return; }
        if (caller.Actor is not Actor.Person person || caller.RemoteVerified || caller.Conversation is not null || AppPrincipal.IsApp(person.Principal))
        {
            throw new UnauthorizedAccessException($"Sharing resources in brain '{Id.Brain.Value}' requires a present person or compiled host neuron, not {caller.Actor.GetType().Name}.");
        }
        if (caller.Agency is Agency.Direct or Agency.OwnerSurface) { return; }
        if (caller.Inside && caller.Via is { } via && via.Brain == Id.Brain && Context.ClassOf(via.Type) is { } viaClass && !viaClass.Assembly.IsCollectible) { return; }
        throw new UnauthorizedAccessException($"Sharing resources in brain '{Id.Brain.Value}' requires a present person or compiled host neuron.");
    }
}
