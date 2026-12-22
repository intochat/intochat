namespace IntoChat.Modules.Sqlite;

[IntoChat.Contracts.NeuronAlias("sqlite"), IntoChat.Contracts.DefaultNeuronType("sqlite")]
public interface ISqlite
{
    [IntoChat.Contracts.ReadOnlyCall]
    Task<SqliteQueryResult> Query(SqliteQuery query);

    Task<SqliteExecuteResult> Execute(SqliteExecuteCommand command);

    [IntoChat.Contracts.ReadOnlyCall]
    Task<SqliteSchema> ReadSchema(ReadSqliteSchema query);

    [IntoChat.Contracts.ReadOnlyCall]
    Task<SqliteConnectionInfo> ReadConnection();
}
