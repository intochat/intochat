using IntoChat.Components;

namespace IntoChat.Units;

public sealed record OffersState(Offer[] Offers)
{
    public OffersState() : this([]) { }
}

[Signal("component.offer-changed")]
public sealed record OfferChanged(NeuronId? Resource, string To, Role? Role) : Signal;
