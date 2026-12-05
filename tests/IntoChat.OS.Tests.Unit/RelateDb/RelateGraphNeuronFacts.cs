using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.RelateDb;

public sealed class RelateGraphNeuronFacts
{
    private static readonly BrainId OwnerBrain = new("relate-neuron-owner");
    private static readonly BrainId OtherBrain = new("relate-neuron-other");

    [Fact]
    public void IRelateGraph_does_not_inherit_IDisposable_or_expose_QueryAsync()
    {
        Assert.False(typeof(IDisposable).IsAssignableFrom(typeof(IRelateGraph)));
        Assert.False(typeof(IRelateGraphStore).IsAssignableFrom(typeof(IRelateGraph)));
        Assert.Null(typeof(IRelateGraph).GetMethod("QueryAsync"));
        Assert.Null(typeof(IRelateGraph).GetMethod("Dispose"));
        Assert.NotNull(typeof(IRelateGraph).GetMethod(nameof(IRelateGraph.QueryRead)));
        Assert.NotNull(typeof(IRelateGraph).GetMethod(nameof(IRelateGraph.Mutate)));
        Assert.NotNull(typeof(IRelateGraph).GetMethod(nameof(IRelateGraph.QueryBoundedAsync)));
        Assert.NotNull(typeof(IRelateGraph).GetMethod(nameof(IRelateGraph.UpsertNodeAsync)));
        Assert.NotNull(typeof(IRelateGraph).GetMethod(nameof(IRelateGraph.UpsertRelationshipAsync)));
        Assert.NotNull(typeof(IRelateGraph).GetMethod(nameof(IRelateGraph.SnapshotAsync)));
    }

    [Fact]
    public async Task All_methods_enforce_same_brain_and_write_methods_refuse_unauthorized_callers()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new RecordingRelateStore();
        var services = new ServiceCollection()
            .AddSingleton<IRelateGraphs>(new FixedRelateGraphs(store))
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<RelateGraphNeuron>();

        var graph = os.Brain.Get<IRelateGraph>();
        var alice = new Actor.Person("alice", "alice");

        // Missing caller is refused on all methods.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.QueryRead("RETURN 1", ct: ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.SnapshotAsync(ct: ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.QueryBoundedAsync("RETURN 1", null, new RelateQueryBounds(10, AllowWrites: false), ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.Mutate("CREATE (:A)", ct: ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.UpsertNodeAsync("A", "id", "1", ct: ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.UpsertRelationshipAsync("A", "id", "1", "REL", "B", "id", "2", ct: ct));

        // Cross-brain caller is refused on all methods, even if owner of the other brain.
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("mallory", "mallory", OtherBrain), Standing.Owner)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.QueryRead("RETURN 1", ct: ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.SnapshotAsync(ct: ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.QueryBoundedAsync("RETURN 1", null, new RelateQueryBounds(10, AllowWrites: false), ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.Mutate("CREATE (:A)", ct: ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.UpsertNodeAsync("A", "id", "1", ct: ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => graph.UpsertRelationshipAsync("A", "id", "1", "REL", "B", "id", "2", ct: ct));
        }

        // Same-brain non-owner / ungranted callers may read, but are refused write operations.
        Caller[] readOnlyCallers =
        [
            TestCallers.Stand(os.Edge.Person("bob", "bob", OwnerBrain), Standing.Member),
            os.Edge.Person("alice", "alice", OwnerBrain),
            os.Edge.VerifiedRemotePerson("alice", "alice", OwnerBrain),
            os.Edge.Agent(alice, OwnerBrain),
            os.Edge.App("ungranted-app", alice, OwnerBrain),
        ];

        foreach (var caller in readOnlyCallers)
        {
            using (os.Edge.Enter(caller))
            {
                var readResult = await graph.QueryRead("RETURN 1 AS ok", ct: ct);
                Assert.True(readResult.Succeeded);

                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    graph.QueryBoundedAsync("CREATE (:Blocked)", null, new RelateQueryBounds(10, AllowWrites: true), ct));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    graph.Mutate("CREATE (:Blocked)", ct: ct));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    graph.UpsertNodeAsync("Blocked", "id", "1", ct: ct));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    graph.UpsertRelationshipAsync("Blocked", "id", "1", "REL", "Blocked", "id", "2", ct: ct));
            }
        }
    }

    [Fact]
    public async Task QueryBoundedAsync_clamps_max_rows_and_writes_publish_RelateGraphMutated()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new RecordingRelateStore();
        var services = new ServiceCollection()
            .AddSingleton<IRelateGraphs>(new FixedRelateGraphs(store))
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<RelateGraphNeuron>();

        var graphId = new NeuronId(OwnerBrain, IRelateGraph.TypeName, IRelateGraph.DefaultKey);
        var graph = os.Brain.Get<IRelateGraph>();
        var owner = TestCallers.Stand(os.Edge.Person("alice", "alice", OwnerBrain), Standing.Owner);

        using (os.Edge.Enter(owner))
        {
            await graph.QueryBoundedAsync("RETURN 1", null, new RelateQueryBounds(0, AllowWrites: false), ct);
            Assert.Equal(1, store.LastBounds?.MaxRows);

            await graph.QueryBoundedAsync("RETURN 1", null, new RelateQueryBounds(50_000, AllowWrites: false), ct);
            Assert.Equal(10_000, store.LastBounds?.MaxRows);

            // Reads do not publish RelateGraphMutated.
            Assert.Empty(os.Journal(OwnerBrain).Signals(graphId).Select(static s => s.Signal).OfType<RelateGraphMutated>());

            await graph.Mutate("CREATE (:Node {id: '1'})", ct: ct);
            await graph.UpsertNodeAsync("Node", "id", "2", ct: ct);
            await graph.UpsertRelationshipAsync("Node", "id", "1", "LINKS", "Node", "id", "2", ct: ct);
            await graph.QueryBoundedAsync("MATCH (n) SET n.ok = true", null, new RelateQueryBounds(100, AllowWrites: true), ct);
        }

        // Module and kernel callers are also permitted to write.
        using (os.Edge.Enter(os.Edge.Module("swe", OwnerBrain)))
        {
            await graph.UpsertNodeAsync("Node", "id", "3", ct: ct);
        }

        using (os.Edge.Enter(os.Edge.Kernel(OwnerBrain)))
        {
            await graph.Mutate("CREATE (:Node {id: '4'})", ct: ct);
        }

        var signals = os.Journal(OwnerBrain).Signals(graphId)
            .Select(static s => s.Signal)
            .OfType<RelateGraphMutated>()
            .ToArray();
        Assert.Equal(6, signals.Length);
        Assert.Contains(signals, s => s.NodesCreated == 1);
        Assert.Contains(signals, s => s.RelationshipsCreated == 1);
        Assert.Contains(signals, s => s.PropertiesSet == 1);
    }

    [Fact]
    public async Task Authorized_app_with_identity_grant_can_mutate_while_ungranted_app_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new RecordingRelateStore();
        var identity = new StubIdentityClient(allowedApp: "script.scrum-master");
        var services = new ServiceCollection()
            .AddSingleton<IRelateGraphs>(new FixedRelateGraphs(store))
            .AddSingleton<IIdentityClient>(identity)
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<RelateGraphNeuron>();

        var graph = os.Brain.Get<IRelateGraph>();
        var alice = new Actor.Person("alice", "alice");

        using (os.Edge.Enter(os.Edge.App("script.scrum-master", alice, OwnerBrain)))
        {
            var result = await graph.UpsertNodeAsync("Story", "id", "OS-1", ct: ct);
            Assert.True(result.Succeeded);
        }

        using (os.Edge.Enter(os.Edge.App("other-app", alice, OwnerBrain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                graph.UpsertNodeAsync("Story", "id", "OS-2", ct: ct));
        }
    }

    private sealed class FixedRelateGraphs(IRelateGraphStore store) : IRelateGraphs
    {
        public IRelateGraphStore For(BrainId brain) => store;
    }

    private sealed class RecordingRelateStore : IRelateGraphStore
    {
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public RelateQueryBounds? LastBounds { get; private set; }

        public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
        {
            LastBounds = bounds;
            return Task.FromResult(bounds.AllowWrites
                ? new RelateQueryResult([], [], 1.0, NodesCreated: 1, PropertiesSet: 1)
                : new RelateQueryResult(["ok"], [new Dictionary<string, object?>(StringComparer.Ordinal) { ["ok"] = 1 }], 1.0));
        }

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 1.0, NodesCreated: 1, PropertiesSet: 1));

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 1.0, RelationshipsCreated: 1));

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(StringComparer.Ordinal), true));

        public void Dispose() { }
    }

    private sealed class StubIdentityClient(string allowedApp) : IIdentityClient
    {
        public Task<CallDecision?> Authorize(Caller? caller, CallRequest request)
        {
            var allowed = caller?.Actor is Actor.App app && string.Equals(app.Key, allowedApp, StringComparison.Ordinal);
            return Task.FromResult<CallDecision?>(allowed
                ? CallDecision.Allow()
                : CallDecision.Deny(CallDenial.MissingGrant, "Not granted"));
        }

        public Task<Account?> ReadAccount(string accountId) => throw new NotImplementedException();
        public Task<Account?> OwnerOfBrain(string brainId) => throw new NotImplementedException();
        public Task EnsureAccount(Account account) => throw new NotImplementedException();
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind) => throw new NotImplementedException();
        public Task<BrainProvision> EnsureBrain(Member owner) => throw new NotImplementedException();
        public Task<BrainProvision> ProvisionOwner(Member owner) => throw new NotImplementedException();
        public Task<bool> IsRegistered(string principalId) => throw new NotImplementedException();
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName) => throw new NotImplementedException();
        public Task<BrainProvision?> CompleteRegistration(string principalId) => throw new NotImplementedException();
        public Task<BrainEntry[]> BrainsOf(string principalId) => throw new NotImplementedException();
        public Task<BrainKind> KindOf(string brainScopeId) => throw new NotImplementedException();
        public Task<bool> BrainExists(string brainScopeId) => throw new NotImplementedException();
        public Task<Member?> Membership(string brainScopeId, string principalId) => throw new NotImplementedException();
        public Task<Member?> EnsureMember(Member member) => throw new NotImplementedException();
        public Task RemoveMember(string brainScopeId, string accountId) => throw new NotImplementedException();
        public Task RemovePrincipalMember(string brainScopeId, string principalId) => throw new NotImplementedException();
        public Task<Grant[]> ListGrants(string brainScopeId) => throw new NotImplementedException();
        public Task<Grant> GrantAsOwner(string brainId, Grant grant) => throw new NotImplementedException();
        public Task RevokeAsOwner(string brainId, string grantId) => throw new NotImplementedException();
        [Obsolete("Use RevokeAsOwner with grantId")]
        public Task RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode) => throw new NotImplementedException();
    }
}
