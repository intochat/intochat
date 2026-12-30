using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;
using IntoChat.Testing.Conformance.Storage;
using IntoChat.Kernel.Composition.Capabilities;

namespace IntoChat.Tests.Unit.Kernel;

// A bound connection's storage never runs a provider call with no caller, and never as an implicit kernel.
public sealed class ConnectionStorageCallerFacts
{
    private const string Key = "alice/drive/c1";

    [Fact]
    public async Task ACallWithNoCallerIsRefused()
    {
        await using var os = RingZeroTestHarness.Create();
        var storage = new ConnectionStorage(new InMemoryStorage(), Key, edge: os.Edge);

        Assert.Null(os.Callers.Current);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => storage.Roots(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ABoundConnectionWithoutAnEdgeFails()
    {
        await using var os = RingZeroTestHarness.Create();
        var storage = new ConnectionStorage(new InMemoryStorage(), Key);

        using (os.Edge.Enter(os.Edge.Person("alice", "alice", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => storage.Roots(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task APersonCallsTheProviderAsThemselves()
    {
        await using var os = RingZeroTestHarness.Create();
        Caller? observed = null;
        var backing = new InMemoryStorage();
        var spy = new CallerCapturingStorage(backing, () => observed = os.Callers.Current);
        var storage = new ConnectionStorage(spy, Key, edge: os.Edge);

        using (os.Edge.Enter(os.Edge.Person("alice", "alice", new BrainId("alice"))))
        {
            _ = await storage.Roots(TestContext.Current.CancellationToken);
        }

        Assert.NotNull(observed);
        var person = Assert.IsType<Actor.Person>(observed.Actor);
        Assert.Equal("alice", person.Principal);
        Assert.Equal("alice", person.Account);
        Assert.Equal(new BrainId("alice"), observed.Brain);
    }

    [Fact]
    public async Task AnAppCallerIsPreservedAndNotElevatedToKernel()
    {
        await using var os = RingZeroTestHarness.Create();
        Caller? observed = null;
        var backing = new InMemoryStorage();
        var spy = new CallerCapturingStorage(backing, () => observed = os.Callers.Current);
        var storage = new ConnectionStorage(spy, Key, edge: os.Edge);
        var expected = os.Edge.App("alice/apps/files", new Actor.Person("alice", "alice"), new BrainId("alice"));

        using (os.Edge.Enter(expected))
        {
            _ = await storage.Roots(TestContext.Current.CancellationToken);
        }

        Assert.NotNull(observed);
        var app = Assert.IsType<Actor.App>(observed.Actor);
        Assert.Equal("alice/apps/files", app.Key);
        Assert.Equal(new BrainId("alice"), observed.Brain);
        Assert.False(observed.Actor is Actor.Kernel);
    }

    [Fact]
    public async Task BrokerBoundAppReadsSucceedAndUnapprovedAppWritesCannotBypassConfirmation()
    {
        await using var os = RingZeroTestHarness.Create();
        var brain = new BrainId("alice");
        var neuronId = new NeuronId(brain, "local-cloud", "main");
        var connectionKey = "alice/local-cloud/main";
        var backing = new InMemoryStorage();
        var gated = new GatedStorage(backing, neuronId, () => os.Callers.Current, confirmations: null);
        var storage = new ConnectionStorage(gated, connectionKey, edge: os.Edge);
        var appCaller = os.Edge.App("alice/apps/notes", new Actor.Person("alice", "alice"), brain);

        using (os.Edge.Enter(appCaller))
        {
            var roots = await storage.Roots(TestContext.Current.CancellationToken);
            var root = Assert.Single(roots);

            // Unapproved Actor.App write cannot bypass StorageWriteGate (even with WorkspaceDirect policy)
            // because ConnectionStorage no longer lifts Actor.App to Actor.Kernel.
            await Assert.ThrowsAsync<IntoChat.Sdk.Storage.Denied>(() =>
                storage.Write(IntoChat.Sdk.Storage.WritePlan.CreateFolder(root.Id, "unapproved"), TestContext.Current.CancellationToken));
        }
    }

    private sealed class CallerCapturingStorage(IntoChat.Sdk.Storage.IStorage inner, Action capture) : IntoChat.Sdk.Storage.IStorage
    {
        public Task<IntoChat.Sdk.Storage.StorageDescriptor> Describe(CancellationToken ct = default) { capture(); return inner.Describe(ct); }
        public Task<IReadOnlyList<IntoChat.Sdk.Storage.Item>> Roots(CancellationToken ct = default) { capture(); return inner.Roots(ct); }
        public Task<IntoChat.Sdk.Storage.Page<IntoChat.Sdk.Storage.Item>> List(IntoChat.Sdk.Storage.ItemId folder, IntoChat.Sdk.Storage.ListQuery query, CancellationToken ct = default) { capture(); return inner.List(folder, query, ct); }
        public Task<IntoChat.Sdk.Storage.Item> Stat(IntoChat.Sdk.Storage.ItemId id, CancellationToken ct = default) { capture(); return inner.Stat(id, ct); }
        public Task<IntoChat.Sdk.Storage.Content> Read(IntoChat.Sdk.Storage.ItemId id, IntoChat.Sdk.Storage.ByteRange? range, CancellationToken ct = default) { capture(); return inner.Read(id, range, ct); }
        public Task<IntoChat.Sdk.Storage.Operations.OperationId> Write(IntoChat.Sdk.Storage.WritePlan plan, CancellationToken ct = default) { capture(); return inner.Write(plan, ct); }
        public Task<IntoChat.Sdk.Storage.Page<IntoChat.Sdk.Storage.Item>> Search(IntoChat.Sdk.Storage.SearchQuery query, CancellationToken ct = default) { capture(); return inner.Search(query, ct); }
        public Task<IReadOnlyList<IntoChat.Sdk.Storage.Item>> Ancestors(IntoChat.Sdk.Storage.ItemId id, CancellationToken ct = default) { capture(); return inner.Ancestors(id, ct); }
        public Task<IntoChat.Sdk.Storage.StorageReadStream> OpenRead(IntoChat.Sdk.Storage.ItemId item, IntoChat.Sdk.Storage.ByteRange? range, CancellationToken ct = default) { capture(); return inner.OpenRead(item, range, ct); }
        public Task<IntoChat.Sdk.Storage.StorageWriteStream> OpenWrite(IntoChat.Sdk.Storage.WritePlan plan, CancellationToken ct = default) { capture(); return inner.OpenWrite(plan, ct); }
    }

    private sealed class GatedStorage(
        IntoChat.Sdk.Storage.IStorage inner,
        NeuronId neuronId,
        Func<Caller?> caller,
        IntoChat.Sdk.Tools.Confirmation.IConfirmations? confirmations) : IntoChat.Sdk.Storage.IStorage
    {
        public Task<IntoChat.Sdk.Storage.StorageDescriptor> Describe(CancellationToken ct = default) => inner.Describe(ct);
        public Task<IReadOnlyList<IntoChat.Sdk.Storage.Item>> Roots(CancellationToken ct = default) => inner.Roots(ct);
        public Task<IntoChat.Sdk.Storage.Page<IntoChat.Sdk.Storage.Item>> List(IntoChat.Sdk.Storage.ItemId folder, IntoChat.Sdk.Storage.ListQuery query, CancellationToken ct = default) => inner.List(folder, query, ct);
        public Task<IntoChat.Sdk.Storage.Item> Stat(IntoChat.Sdk.Storage.ItemId id, CancellationToken ct = default) => inner.Stat(id, ct);
        public Task<IntoChat.Sdk.Storage.Content> Read(IntoChat.Sdk.Storage.ItemId id, IntoChat.Sdk.Storage.ByteRange? range, CancellationToken ct = default) => inner.Read(id, range, ct);
        public async Task<IntoChat.Sdk.Storage.Operations.OperationId> Write(IntoChat.Sdk.Storage.WritePlan plan, CancellationToken ct = default)
        {
            await IntoChat.Capabilities.Storage.Gating.StorageWriteGate.AuthorizeAsync(
                neuronId, inner, plan, caller(), authorizer: null, brain: null, confirmations, IntoChat.Capabilities.Storage.Gating.StorageWritePolicy.WorkspaceDirect, ct);
            return await inner.Write(plan, ct);
        }
        public Task<IntoChat.Sdk.Storage.Page<IntoChat.Sdk.Storage.Item>> Search(IntoChat.Sdk.Storage.SearchQuery query, CancellationToken ct = default) => inner.Search(query, ct);
        public Task<IReadOnlyList<IntoChat.Sdk.Storage.Item>> Ancestors(IntoChat.Sdk.Storage.ItemId id, CancellationToken ct = default) => inner.Ancestors(id, ct);
        public Task<IntoChat.Sdk.Storage.StorageReadStream> OpenRead(IntoChat.Sdk.Storage.ItemId item, IntoChat.Sdk.Storage.ByteRange? range, CancellationToken ct = default) => inner.OpenRead(item, range, ct);
        public Task<IntoChat.Sdk.Storage.StorageWriteStream> OpenWrite(IntoChat.Sdk.Storage.WritePlan plan, CancellationToken ct = default) => inner.OpenWrite(plan, ct);
    }
}
