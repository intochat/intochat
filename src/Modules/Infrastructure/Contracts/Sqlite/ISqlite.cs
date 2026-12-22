namespace IntoChat.OS.Modules.Sqlite;

[IntoChat.OS.Contracts.NeuronAlias("sqlite"), IntoChat.OS.Contracts.DefaultNeuronType("sqlite")]
public interface ISqlite
{
    [IntoChat.OS.Contracts.ReadOnlyCall]
    Task<SqliteQueryResult> Query(SqliteQuery query);

    Task<SqliteExecuteResult> Execute(SqliteExecuteCommand command);

    [IntoChat.OS.Contracts.ReadOnlyCall]
    Task<SqliteSchema> ReadSchema(ReadSqliteSchema query);

    [IntoChat.OS.Contracts.ReadOnlyCall]
    Task<SqliteConnectionInfo> ReadConnection();
}
