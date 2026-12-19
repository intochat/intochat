using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Contracts;

namespace DigitalBrain.Capabilities.Connections.Requests;

[NeuronAlias("integrations.accounts"), DefaultNeuronType("integrations.accounts"), DefaultNeuronKey("main")]
public interface IConnectionRequests
{
    static string Key(string brainId) => $"{brainId}/main";

    [ReadOnlyCall] Task<ConnectorKind[]> ListKinds();

    [ReadOnlyCall] Task<ConnectionRef[]> ListPending();

    [ReadOnlyCall] Task<ConnectionSummary[]> ListConnections();

    Task Reorder(string[] keys);

    Task<ConnectionRef> Request(string kind);

    [ReadOnlyCall] Task<ConnectorOffer[]> ListOffers();
}

public sealed record ConnectionRef(string Kind, string Id);

public sealed record ConnectorOffer(string Id, string DisplayName, bool Available, bool Connected);

public sealed record ConnectorKind(string Id, string DisplayName);

public sealed record ConnectionSummary(
    string Kind,
    string Id,
    string Neuron,
    string Status,
    string? Account,
    DateTimeOffset? LastProbedAt)
{

    public string[] Provides { get; init; } = [];

    public int Order { get; init; }
}

[Signal("integrations.account-requested")]
public sealed record ConnectionRequested(string Kind, string Id) : Signal;

[Signal("integrations.connections-changed")]
public sealed record ConnectionsChanged(long Revision) : Signal;
