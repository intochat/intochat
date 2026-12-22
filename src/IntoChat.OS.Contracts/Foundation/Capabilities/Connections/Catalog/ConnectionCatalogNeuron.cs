using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Neurons;

namespace DigitalBrain.Capabilities.Connections.Catalog;

[Neuron(IConnectionCatalog.TypeName)]
public sealed class ConnectionCatalogNeuron(IConnectorOffers? offers = null)
    : Neuron<ConnectionCatalog>, IConnectionCatalog, IConnectionRequests
{
    private IConnectorOffers? _offers = offers;
    private IDeploymentCredentials? _credentials;

    private string BrainId => Id.Brain.Value;
    private IConnectorOffers Offers => _offers ??= ResolveOffers();
    private IDeploymentCredentials? Credentials => _credentials ??= Seat.Services.GetService(typeof(IDeploymentCredentials)) as IDeploymentCredentials;

    private IConnectorOffers ResolveOffers()
        => Seat.Services.GetService(typeof(IConnectorOffers)) as IConnectorOffers
           ?? new DefaultConnectorOffers(
               Seat.Services.GetService(typeof(IReadOnlyList<ConnectorDefinition>)) as IReadOnlyList<ConnectorDefinition>,
               Seat.Services.GetService(typeof(ConnectionNeuronTypes)) as ConnectionNeuronTypes);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await Context.Wires.EnsureBrainWide(
            typeof(ConnectionConnected), typeof(ConnectionExpired), typeof(ConnectionFailing),
            typeof(ConnectionAdopted), typeof(ConnectionDisconnected), typeof(ConnectionDescribed)).ConfigureAwait(true);
    }

    [On]
    public Task On(ConnectionConnected signal)
    {
        var key = ConnectionKeys.For(BrainId, signal.ConnectorId, signal.ConnectionId);
        var lastProbed = signal.ProbedAt ?? State.RowOf(key)?.LastProbedAt;
        return Apply(State.Put(new CatalogRow(key, signal.ConnectorId, signal.ConnectionId, ConnectionStatus.Connected, signal.Account, lastProbed) { Detail = null }));
    }

    [On]
    public Task On(ConnectionExpired signal)
    {
        var key = ConnectionKeys.For(BrainId, signal.ConnectorId, signal.ConnectionId);
        var existing = State.RowOf(key);
        return Apply(State.Put(new CatalogRow(key, signal.ConnectorId, signal.ConnectionId, ConnectionStatus.Expired, existing?.Account, signal.ProbedAt ?? existing?.LastProbedAt)));
    }

    [On]
    public Task On(ConnectionFailing signal)
    {
        var key = ConnectionKeys.For(BrainId, signal.ConnectorId, signal.ConnectionId);
        var existing = State.RowOf(key);
        return Apply(State.Put(new CatalogRow(key, signal.ConnectorId, signal.ConnectionId, ConnectionStatus.Failing, existing?.Account, signal.ProbedAt ?? existing?.LastProbedAt) { Detail = signal.Detail }));
    }

    [On]
    public Task On(ConnectionAdopted signal)
    {
        var key = ConnectionKeys.For(BrainId, signal.ConnectorId, signal.ConnectionId);
        return Apply(State.Put(new CatalogRow(key, signal.ConnectorId, signal.ConnectionId, ConnectionStatus.Disconnected, signal.Account, State.RowOf(key)?.LastProbedAt)));
    }

    [On]
    public Task On(ConnectionDisconnected signal)
        => Apply(State.Without(ConnectionKeys.For(BrainId, signal.ConnectorId, signal.ConnectionId)));

    [On]
    public Task On(ConnectionDescribed described)
    {
        var key = ConnectionKeys.For(BrainId, described.ConnectorId, described.ConnectionId);
        var existing = State.RowOf(key) ?? new CatalogRow(key, described.ConnectorId, described.ConnectionId, ConnectionStatus.Disconnected, null, null);
        return Apply(State.Put(existing with { DisplayName = described.DisplayName, Endpoint = described.Endpoint, ToolCount = described.ToolCount }));
    }

    private Task Apply(ConnectionCatalog next)
        => ReferenceEquals(next, State)
            ? Task.CompletedTask
            : Save(next with { Revision = State.Revision + 1 }, new ConnectionsChanged(State.Revision + 1));

    public Task Subscribed() => Task.CompletedTask;
    public Task<ConnectionCatalog> Read() => Task.FromResult(State);

    public async Task<ConnectionsView> Project()
    {
        var rows = ConnectionCatalogProjection.Ordered(State, State.Rows).Select(row => ConnectionCatalogProjection.ToRow(Offers, row)).ToArray();
        return new ConnectionsView(rows, await ConnectionCatalogProjection.OffersAsync(State, Offers, Credentials).ConfigureAwait(true));
    }

    public Task<ConnectorKind[]> ListKinds()
        => Task.FromResult(Offers.Declared.Select(d => new ConnectorKind(d.Id, d.DisplayName)).ToArray());

    public Task<ConnectionRef[]> ListPending() => Task.FromResult<ConnectionRef[]>([.. State.Pending]);

    public Task<ConnectionSummary[]> ListConnections()
        => Task.FromResult(ConnectionCatalogProjection.BuildSummaries(State, Offers));

    public async Task Reorder(string[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var known = State.Rows.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var listed = keys.Where(known.Contains).Distinct(StringComparer.Ordinal).ToList();
        var order = listed.Concat(ConnectionCatalogProjection.OrderedKeys(State, known).Where(key => !listed.Contains(key, StringComparer.Ordinal))).ToArray();
        if (order.SequenceEqual(State.Order, StringComparer.Ordinal)) { return; }
        var next = State with { Revision = State.Revision + 1, Order = order };
        await Save(next, new ConnectionsChanged(next.Revision)).ConfigureAwait(true);
    }

    public async Task<ConnectionRef> Request(string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        var id = kind.Trim();
        var known = Offers.Offered;
        if (known.Count > 0) { await Check("Request", new IntegrationIsAvailable(kind, known.Any(definition => definition.Id == id))).ConfigureAwait(true); }
        var account = new ConnectionRef(id, Guid.NewGuid().ToString("n"));
        await Save(State with { Pending = [.. State.Pending, account] }, new ConnectionRequested(account.Kind, account.Id)).ConfigureAwait(true);
        return account;
    }

    public Task<ConnectorOffer[]> ListOffers()
    {
        var known = Offers.Offered;
        if (known.Count == 0) { return Task.FromResult<ConnectorOffer[]>([]); }
        var connected = State.Rows.Where(row => row.Status == ConnectionStatus.Connected).Select(row => row.ConnectorId).ToHashSet(StringComparer.Ordinal);
        var result = known.Where(c => c.OAuthMethods is { Length: > 0 })
            .Select(c => new ConnectorOffer(c.Id, c.DisplayName, true, connected.Contains(c.Id))).ToArray();
        return Task.FromResult(result);
    }
}
