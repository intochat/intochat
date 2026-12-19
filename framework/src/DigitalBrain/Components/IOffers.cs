using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace DigitalBrain.Components;

[NeuronAlias("component.offers"), DefaultNeuronType("component.offers"), DefaultNeuronKey(DefaultKey)]
public interface IOffers
{
    public const string DefaultKey = "default";

    Task Offer(NeuronId resource, string to, Role role, CancellationToken ct = default);

    Task Revoke(NeuronId resource, string to, CancellationToken ct = default);

    Task RevokeAll(string to, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<Offer[]> List(CancellationToken ct = default);

    [Internal, ReadOnlyCall]
    Task<Role?> RoleOf(NeuronId resource, string account, CancellationToken ct = default);
}
