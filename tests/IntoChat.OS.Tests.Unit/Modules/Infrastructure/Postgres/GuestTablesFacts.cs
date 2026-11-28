using DigitalBrain.Brains;
using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Tests.Support.Conformance;
using IntoChat.OS.Tests.Support.Fakes.Postgres;

namespace IntoChat.OS.Modules.Postgres.Tests.Unit;

// A try-* guest's tables live in RAM: they behave like any table store, never reach the durable store while the brain is
// ephemeral, move there on the first operation after the brain is claimed, and leave RAM a day after nobody touches them.
public sealed class GuestTablesFacts
{
    private const string Guest = "try-0123456789abcdef0123456789abcdef";
    private static readonly TableDefinition People = new([new("id", "text"), new("name", "text")], ["id"]);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public sealed class RamConformance : TableStoreConformanceKit
    {
        internal override ITableStore CreateStore()
            => new GuestTables(() => new Residency(Guest)).Route(Guest, new FakeTableStore())!;
    }

    [Fact]
    public async Task AnEphemeralBrainsTablesNeverReachTheDurableStore()
    {
        var durable = new FakeTableStore();
        var guests = new GuestTables(() => new Residency(Guest));
        var store = Assert.IsType<ITableStore>(guests.Route(Guest, durable), exactMatch: false);

        await store.DefineAsync(TablePlacement.Shared, "people", People, Ct);
        Assert.True(await store.UpsertAsync(TablePlacement.Shared, "people", People, [new("id", "\"ada\"")], [new("name", "\"Ada\"")], Ct));

        Assert.Empty(durable.Tables);
        Assert.Equal(1, guests.TableCount(Guest));
        Assert.Null(guests.Route("brain-alice", durable));
    }

    [Fact]
    public async Task ClaimingTheBrainMovesEachTableIntoTheDurableStoreOnItsFirstUse()
    {
        var durable = new FakeTableStore();
        var residency = new Residency(Guest);
        var guests = new GuestTables(() => residency);
        var ram = guests.Route(Guest, durable)!;
        await ram.DefineAsync(TablePlacement.Shared, "people", People, Ct);
        await ram.UpsertAsync(TablePlacement.Shared, "people", People, [new("id", "\"ada\"")], [new("name", "\"Ada\"")], Ct);
        await ram.UpsertAsync(TablePlacement.Shared, "people", People, [new("id", "\"bob\"")], [new("name", "\"Bob\"")], Ct);

        residency.Claim(Guest);
        var promoting = guests.Route(Guest, durable)!;
        var rows = await promoting.PageAsync(TablePlacement.Shared, "people", People, 0, 10, Ct);

        Assert.Equal(2, rows.Length);
        Assert.Equal(["people"], durable.Tables);
        Assert.Equal(0, guests.TableCount(Guest));
        Assert.Null(guests.Route(Guest, durable));
    }

    [Fact]
    public async Task AFailedMoveKeepsTheRowsInRamForTheNextOperation()
    {
        var durable = new FakeTableStore();
        var residency = new Residency(Guest);
        var guests = new GuestTables(() => residency);
        var ram = guests.Route(Guest, durable)!;
        await ram.DefineAsync(TablePlacement.Shared, "people", People, Ct);
        await ram.UpsertAsync(TablePlacement.Shared, "people", People, [new("id", "\"ada\"")], [new("name", "\"Ada\"")], Ct);
        residency.Claim(Guest);

        durable.FailNext();
        await Assert.ThrowsAsync<PostgresUnavailableException>(() => guests.Route(Guest, durable)!.PageAsync(TablePlacement.Shared, "people", People, 0, 10, Ct));
        Assert.Equal(1, guests.TableCount(Guest));

        Assert.Single(await guests.Route(Guest, durable)!.PageAsync(TablePlacement.Shared, "people", People, 0, 10, Ct));
    }

    [Fact]
    public async Task TablesNobodyTouchesForADayAfterTheGuestExpiredLeaveRam()
    {
        var clock = new Clock();
        var residency = new Residency(Guest);
        var guests = new GuestTables(() => residency, clock);
        await guests.Route(Guest, new FakeTableStore())!.DefineAsync(TablePlacement.Shared, "people", People, Ct);

        residency.Claim(Guest);
        clock.Advance(GuestTables.Unclaimed + TimeSpan.FromMinutes(2));

        Assert.Null(guests.Route(Guest, new FakeTableStore()));
        Assert.Equal(0, guests.TableCount(Guest));
    }

    [Fact]
    public async Task AGuestBrainKeepsABoundedNumberOfTables()
    {
        var store = new GuestTables(() => new Residency(Guest)).Route(Guest, new FakeTableStore())!;
        for (var i = 0; i < GuestTables.MaxTablesPerBrain; i++)
        {
            await store.DefineAsync(TablePlacement.Shared, $"t{i}", People, Ct);
        }
        await Assert.ThrowsAsync<PostgresQueryException>(() => store.DefineAsync(TablePlacement.Shared, "one_more", People, Ct));
    }

    private sealed class Residency(params string[] ephemeral) : IBrainResidencyRegistry
    {
        private readonly HashSet<string> live = [.. ephemeral];

        public void Claim(string brain) => live.Remove(brain);

        public bool TryGetEphemeral(string brainId, out BrainResidency.Ephemeral residency)
        {
            residency = BrainResidency.Ephemeral.Default;
            return live.Contains(brainId);
        }

        public bool TryGetResidency(string brainId, out BrainResidency residency)
        {
            residency = BrainResidency.Ephemeral.Default;
            return live.Contains(brainId);
        }

        public BrainResidencySnapshot GetSnapshot(string brainId) => BrainResidencySnapshot.Persistent();
        public void Touch(string brainId) { }
        public bool TryConsumeTurn(string brainId, out int remainingTurns) { remainingTurns = 0; return true; }
        public int GetTurnsUsed(string brainId) => 0;
        public void MarkPromoted(string brainId, string ownerPrincipalId) => live.Remove(brainId);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        public void Advance(TimeSpan delta) => now += delta;
        public override DateTimeOffset GetUtcNow() => now;
    }
}
