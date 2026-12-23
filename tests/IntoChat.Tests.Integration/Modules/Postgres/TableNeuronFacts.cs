using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Modules.Apps;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Invites.Contracts;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Fakes;
using IntoChat.Tests.Support.Fakes.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Tests.Integration.Modules.Postgres;

public sealed class TableNeuronFacts
{
    private static readonly TableDefinition BookmarksSchema = new(
        [new("id", "text"), new("title", "text")],
        ["id"]);

    [Fact]
    public async Task ARowUpsertedByItsOwnerIsReadBack()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, f => f.Postgres(), TestContext.Current.CancellationToken);
        var ada = os.Person("ada");
        var id = new NeuronId(ada.Brain, TableNeuron.GrainType, "bookmarks/items");

        using (ada.EnterAsApp("bookmarks"))
        {
            var table = ada.Get<ITable>(id);
            var accepted = await table.Define(BookmarksSchema);
            var changed = await table.Upsert([new("id", "\"1\"")], [new("title", "\"Antigravity\"")]);
            var row = await table.Read([new("id", "\"1\"")]);

            Assert.True(changed);
            Assert.NotNull(row);
            Assert.Equal("\"1\"", row.Single(v => v.Column == "id").Json);
            Assert.Equal("\"Antigravity\"", row.Single(v => v.Column == "title").Json);

            var store = os.Fake<FakeTableStore>();
            Assert.Contains(accepted.Table, store.Tables);
            Assert.Single(store.Rows(accepted.Table));
        }
    }

    [Fact]
    public async Task AnotherAppOfTheSameBrainAndPersonCallerWithNoAppAreRefused()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.TestOS, f => f.Postgres(), TestContext.Current.CancellationToken);
        var ada = os.Person("ada");
        var id = new NeuronId(ada.Brain, TableNeuron.GrainType, "bookmarks/items");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<ITable>(id).Define(BookmarksSchema));

        using (ada.EnterAsApp("bookmarks"))
        {
            var table = ada.Get<ITable>(id);
            await table.Define(BookmarksSchema);
            await table.Upsert([new("id", "\"1\"")], [new("title", "\"Secret\"")]);
        }

        using (ada.EnterAsApp("other-app"))
        {
            var table = ada.Get<ITable>(id);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => table.Read([new("id", "\"1\"")]));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => table.Upsert([new("id", "\"2\"")], [new("title", "\"Nope\"")]));
        }
    }

    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ATableDefinedByAComponentNeuronIsOwnedByThatComponentAndSurvivesReactivation(NeuronRuntimeKind kind)
    {
        await using var os = await JourneyOS.Start(
            kind,
            [.. Journey.SliceModules, typeof(ComponentTableCallerModule)],
            f => f.Postgres(),
            TestContext.Current.CancellationToken);

        var ada = os.Person("ada");
        var researcherId = new NeuronId(ada.Brain, "app.customer-researcher", "main");
        var tableKey = "research/notes";
        var tableId = new NeuronId(ada.Brain, TableNeuron.GrainType, tableKey);

        var physicalTable = await ada.Get<IComponentTableCaller>(researcherId)
            .DefineAndUpsert(tableKey, "\"1\"", "\"Customer insight\"");

        var expectedOwner = new TableOwner(ada.Brain.Value, "app.customer-researcher");
        var expectedPhysical = TablePolicy.PhysicalName(expectedOwner.Key, $"{ada.Brain.Value}/{tableKey}");
        Assert.Equal(expectedPhysical, physicalTable);

        // Another app cannot read the component-owned table.
        using (ada.EnterAsApp("other-app"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Get<ITable>(tableId).Read([new("id", "\"1\"")]));
        }

        // Reactivate every neuron over the same state and read back through the same component neuron.
        await os.Runtime.Restart(TestContext.Current.CancellationToken);

        var title = await ada.Get<IComponentTableCaller>(researcherId).ReadTitle(tableKey, "\"1\"");
        Assert.Equal("\"Customer insight\"", title);
    }
}
