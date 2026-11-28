using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Tests.Support.Conformance;

namespace IntoChat.OS.Modules.Postgres.Tests.Integration.Tables;

// The real TableStore against a live server: DefineAsync's catalog inspection (pg_class/pg_attribute/pg_type) has to parse and
// join on the table being defined, or every define fails with SQLSTATE 42601 before a row is written.
public sealed class PostgresTableStoreFacts : TableStoreConformanceKit
{
    internal override ITableStore CreateStore()
    {
        var connectionString = Environment.GetEnvironmentVariable("INTOCHATOS_POSTGRES_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Skip("Set INTOCHATOS_POSTGRES_TEST_CONNECTION to run the PostgreSQL table store facts.");
        }
        return new RunScopedTables(new TableStore(connectionString), "t" + Guid.NewGuid().ToString("N")[..12]);
    }

    [Fact]
    public async Task DefineInspectsOnlyTheDefinedTablesColumns()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = CreateStore();
        TableDefinition people = new([new("id", "text"), new("age", "number"), new("active", "boolean")], ["id"]);
        TableDefinition other = new([new("code", "text"), new("payload", "jsonb")], ["code"]);

        await store.DefineAsync(TablePlacement.Shared, "people", people, ct);
        await store.DefineAsync(TablePlacement.Shared, "other", other, ct);
        // A second define re-reads the catalog; a join that leaked other tables' columns would report them as incompatible.
        await store.DefineAsync(TablePlacement.Shared, "people", people, ct);
        await store.DefineAsync(TablePlacement.Shared, "other", other, ct);

        Assert.True(await store.UpsertAsync(TablePlacement.Shared, "people", people, [new("id", "\"ada\"")], [new("age", "36"), new("active", "true")], ct));
        var row = Assert.IsType<TableValue[]>(await store.ReadAsync(TablePlacement.Shared, "people", people, [new("id", "\"ada\"")], ct));
        Assert.Contains(row, value => value is { Column: "age", Json: "36" });

        await store.DropAsync(TablePlacement.Shared, "people", ct);
        await store.DropAsync(TablePlacement.Shared, "other", ct);
    }

    // Each run names its tables uniquely so a shared server never sees a schema left by an earlier run. One server stands in for
    // every placement, so each placement gets its own name prefix, as it would get its own database in production.
    private sealed class RunScopedTables(ITableStore inner, string run) : ITableStore
    {
        private string Name(TablePlacement placement, string table)
            => $"{run}_{(int)placement.Kind}{(placement.Name is { } name ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..8] : "")}_{table}";
        public Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct) => inner.DefineAsync(placement, Name(placement, table), definition, ct);
        public Task DropAsync(TablePlacement placement, string table, CancellationToken ct) => inner.DropAsync(placement, Name(placement, table), ct);
        public Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct) => inner.UpsertAsync(placement, Name(placement, table), definition, key, values, ct);
        public Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct) => inner.DeleteAsync(placement, Name(placement, table), definition, key, ct);
        public Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct) => inner.ReadAsync(placement, Name(placement, table), definition, key, ct);
        public Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct) => inner.PageAsync(placement, Name(placement, table), definition, offset, limit, ct);
    }
}
