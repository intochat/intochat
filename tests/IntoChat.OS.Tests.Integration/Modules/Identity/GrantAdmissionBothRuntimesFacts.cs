using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Tests.Integration.Journeys;
using IntoChat.OS.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace IntoChat.OS.Tests.Integration.Modules.Identity;

// The production grant admission path (GrantAccessAdmissionStage -> GrantCallFilterStage -> GrainGrantPolicySource ->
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
            Assert.Contains("requires a valid grant", denied.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    // When no stage decides, the call is refused: the one admission stage fails closed on both runtimes.
    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ACallNoStageDecidesIsDeniedOnBothRuntimes(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(
            kind,
            f => f.Postgres().Configure(services => services.AddSingleton<IAccessAdmissionStage>(sp =>
                new GrantAccessAdmissionStage([new Undecided()], sp.GetRequiredService<ICallerAmbient>()))),
            TestContext.Current.CancellationToken);
        var ada = os.Person("ada");

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ada.Get<ITable>(new NeuronId(ada.Brain, TableNeuron.GrainType, "notes/items")).Define(Schema));
        Assert.Contains("No authorization stage returned a decision", denied.Message, StringComparison.Ordinal);
    }

    private sealed class Undecided : ICallFilterStage
    {
        public ValueTask<CallDecision?> EvaluateAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<CallDecision?>(null);
    }
}
