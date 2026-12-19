using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Storage;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Connections;

public sealed record ConnectionsSubject(
    ICapabilityConnections Connections,
    IConnectionRequests Requests,
    CallerScope Callers)
{
    public Func<string, Task>? AddConnection { get; init; }

    public BrainId Brain { get; init; } = new("kit-brain");

    public string ConnectorKind { get; init; } = "kit-connector";

    public CapabilityId Capability { get; init; } = DigitalBrain.Capabilities.Capability.Storage.V1;

    public Func<CancellationToken, Task<IReadOnlyList<ConnectionRequested>>>? RequestedSignals { get; init; }
}

public abstract class ConnectionsConformance<TConnections> : ConformanceHarness<ConnectionsSubject> where TConnections : ICapabilityConnections
{
    protected abstract Task<ConnectionsSubject> Connect(CancellationToken ct);

    protected sealed override Task<ConnectionsSubject> ConnectSubject(CancellationToken ct) => Connect(ct);

    [Fact(Timeout = Timeout)]
    public async Task ListInOrderIsEmptyForANewBrain()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        using var owner = s.Callers.As(Owner(s));
        var listed = await s.Connections.ListInOrder(s.Brain, ct).ConfigureAwait(false);
        Assert.Empty(listed);
    }

    [Fact(Timeout = Timeout)]
    public async Task RequestThenListPendingContainsIt()
    {
        var (s, _) = await Open().ConfigureAwait(false);
        using var owner = s.Callers.As(Owner(s));
        var requested = await s.Requests.Request(s.ConnectorKind).ConfigureAwait(false);
        Assert.Equal(s.ConnectorKind, requested.Kind);
        Assert.False(string.IsNullOrWhiteSpace(requested.Id));
        var pending = await s.Requests.ListPending().ConfigureAwait(false);
        Assert.Contains(requested, pending);
    }

    [Fact(Timeout = Timeout)]
    public async Task TrackThenListInOrderContainsTheConnection()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        using var owner = s.Callers.As(Owner(s));
        Assert.SkipWhen(s.AddConnection is null, "the subject exposes no connection creation seam");
        var key = ConnectionKeys.For(s.Brain.Value, s.ConnectorKind, Unique("conn"));
        await s.AddConnection!(key).ConfigureAwait(false);
        var listed = await s.Connections.ListInOrder(s.Brain, ct).ConfigureAwait(false);
        Assert.Contains(listed, connection => connection.Key == key);
    }

    [Fact(Timeout = Timeout)]
    public async Task ReorderIsRespectedByListInOrder()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        using var owner = s.Callers.As(Owner(s));
        Assert.SkipWhen(s.AddConnection is null, "the subject exposes no connection creation seam");
        var first = ConnectionKeys.For(s.Brain.Value, s.ConnectorKind, Unique("first"));
        var second = ConnectionKeys.For(s.Brain.Value, s.ConnectorKind, Unique("second"));
        await s.AddConnection!(first).ConfigureAwait(false);
        await s.AddConnection(second).ConfigureAwait(false);
        await s.Requests.Reorder([second, first]).ConfigureAwait(false);
        var listed = await s.Connections.ListInOrder(s.Brain, ct).ConfigureAwait(false);
        Assert.Equal([second, first], listed.Select(connection => connection.Key).ToArray());
    }

    [Fact(Timeout = Timeout)]
    public async Task BindUnknownKeyThrowsNotFound()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        using var owner = s.Callers.As(Owner(s));
        var missing = ConnectionKeys.For(s.Brain.Value, s.ConnectorKind, Unique("missing"));
        await Assert.ThrowsAnyAsync<KeyNotFoundException>(
            () => s.Connections.Bind<IStorage>(s.Brain, missing, "kit-app", ct)).ConfigureAwait(false);
    }

    [Fact(Timeout = Timeout)]
    public async Task RequestConnectionRaisesConnectionRequested()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        using var owner = s.Callers.As(Owner(s));
        await s.Connections.RequestConnection(s.Brain, s.Capability, "kit-app", ct).ConfigureAwait(false);
        var pending = await s.Requests.ListPending().ConfigureAwait(false);
        Assert.Contains(pending, request => request.Kind == s.ConnectorKind);
        if (s.RequestedSignals is not null)
        {
            var signals = await s.RequestedSignals(ct).ConfigureAwait(false);
            Assert.Contains(signals, signal => signal.Kind == s.ConnectorKind);
        }
    }

    private static Caller Owner(ConnectionsSubject s) => new(new Actor.Person("kit-owner", "kit-account"), s.Brain);
}
