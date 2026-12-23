using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Testing;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Identity.Authority;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Tests.Integration.Modules.Identity;

// The production grant admission path (GrantAccessAdmissionStage -> GrainGrantPolicySource ->
// BrainAuthorityDecisions) run by the framework AccessGate on both runtimes; only the directory's storage is in memory.
public sealed class GrantAdmissionBothRuntimesFacts
{
    private static readonly TableDefinition Schema = new(
        [new("id", "text"), new("note", "text")],
        ["id"]);

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task AnAppWithoutAGrantIsDeniedIdenticallyOnTestOSAndSiloAndAdmittedOnceGranted(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(
            kind,
            f => f.Postgres().Grants(),
            TestContext.Current.CancellationToken);

        var ada = os.Person("ada");
        var tableId = new NeuronId(ada.Brain, TableNeuron.GrainType, "bookmarks/items");
        var target = $"{tableId.Type}/{tableId.Brain.Value}/{tableId.Key}";

        // Without a grant, an app calling a neuron outside its own app key is denied by the grant rules on both runtimes.
        using (ada.EnterAsApp("bookmarks"))
        {
            var table = ada.Get<ITable>(tableId);
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => table.Define(Schema));
            Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
        }

        // Adding a Run grant admits the exact same call on both TestOS and Silo.
        var tableGrant = Grant.Tuple(
            owner: "brain:ada",
            grantee: "app:ada/apps/bookmarks",
            target: target,
            relation: GrantRelations.Run);
        var indexGrant = Grant.Tuple(
            owner: "brain:ada",
            grantee: "app:ada/apps/bookmarks",
            target: "postgres.tables/ada/*",
            relation: GrantRelations.Run);
        var store = os.Fake<InMemoryGrantStore>();
        store.Add(tableGrant);
        store.Add(indexGrant);

        using (ada.EnterAsApp("bookmarks"))
        {
            var table = ada.Get<ITable>(tableId);
            await table.Define(Schema);
            var changed = await table.Upsert([new("id", "\"1\"")], [new("note", "\"admitted\"")]);
            Assert.True(changed);
        }

        // Revoking the grant immediately denies subsequent calls on both runtimes.
        store.Revoke(tableGrant.Id);

        using (ada.EnterAsApp("bookmarks"))
        {
            var table = ada.Get<ITable>(tableId);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => table.Read([new("id", "\"1\"")]));
        }
    }

    // A [Public] operation is open to every caller at the AccessPolicy, but it is no grant: an app still needs one, while the
    // owner and the brain's own scheduler are decided by the directory and admitted.
    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task APublicOperationAdmitsTheOwnerAndTheSchedulerButAnAppStillNeedsAGrant(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(
            kind,
            f => f.Grants().Configure(services => services.TryAddSingleton<ModelCatalog>()),
            TestContext.Current.CancellationToken);
        var ada = os.Person("ada");
        var catalogId = new NeuronId(ada.Brain, "ai.models", "main");

        Assert.NotNull(await ada.Get<IModelCatalog>(catalogId).List());

        using (os.Runtime.Edge.Enter(os.Runtime.Edge.Scheduler(ada.Brain)))
        {
            Assert.NotNull(await os.Runtime.Get<IModelCatalog>(catalogId).List());
        }

        using (ada.EnterAsApp("bookmarks"))
        {
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<IModelCatalog>(catalogId).List());
            Assert.Contains("denied by grant policy", denied.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ACallDeniedByGrantStoreIsRefusedOnBothRuntimes(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(
            kind,
            f => f.Postgres().Configure(services => services.AddSingleton<IAppGrantStore>(new DenyAll())),
            TestContext.Current.CancellationToken);
        var ada = os.Person("ada");

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ada.Get<ITable>(new NeuronId(ada.Brain, TableNeuron.GrainType, "notes/items")).Define(Schema));
        Assert.Contains("denied by grant policy", denied.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class DenyAll : IAppGrantStore
    {
        public ValueTask<bool> IsAllowedAsync(Caller caller, NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(false);
    }
}
