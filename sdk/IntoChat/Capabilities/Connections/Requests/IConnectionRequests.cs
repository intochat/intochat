using IntoChat.Contracts;

namespace IntoChat.Capabilities.Connections.Requests;

[NeuronAlias("integrations.accounts"), DefaultNeuronType("integrations.accounts"), DefaultNeuronKey("main")]
public interface IConnectionRequests
{
    static string Key(string brainId) => $"{brainId}/main";

    [Orleans.Concurrency.ReadOnly] Task<ConnectorKind[]> ListKinds();

    [Orleans.Concurrency.ReadOnly] Task<ConnectionRef[]> ListPending();

    [Orleans.Concurrency.ReadOnly] Task<ConnectionSummary[]> ListConnections();

    Task Reorder(string[] keys);

    Task<ConnectionRef> Request(string kind);

    [Orleans.Concurrency.ReadOnly] Task<ConnectorOffer[]> ListOffers();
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
