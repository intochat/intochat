using DigitalBrain;
using IntoChat.Access;
using IntoChat.Components;
using IntoChat.Contracts;

namespace IntoChat.Modules.Postgres.Tables
{
    [Shareable]
    [NeuronAlias("postgres.table"), DefaultNeuronType("postgres.table")]
    public interface ITable
    {
        Task<AcceptedTable> Define(TableDefinition definition);
        [Shared] Task<bool> Upsert(TableValue[] key, TableValue[] values);
        [Shared] Task<bool> Delete(TableValue[] key);
        [Shared, Orleans.Concurrency.ReadOnly] Task<TableValue[]?> Read(TableValue[] key);
        [Shared, Orleans.Concurrency.ReadOnly] Task<TableValue[][]> Page(int offset = 0, int limit = 200);
    }

    public sealed record TableColumn(string Name, string Type);

    public sealed record TableDefinition(TableColumn[] Columns, string[] PrimaryKey);

    public sealed record TableValue(string Column, string Json);

    public sealed record AcceptedTable(string Table, TableDefinition Definition, long Revision);
}

namespace IntoChat.Modules.Postgres.Tables.Signals
{
    [Signal("postgres.table.deleted")]
    public sealed record RowDeleted(string Table, TableValue[] Key) : Signal;

    [Signal("postgres.table.upserted")]
    public sealed record RowUpserted(string Table, TableValue[] Key) : Signal;

    [Signal("postgres.table.defined")]
    public sealed record TableDefined(string Table, long Revision) : Signal;
}
