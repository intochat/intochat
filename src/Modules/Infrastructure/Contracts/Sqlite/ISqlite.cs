namespace IntoChat.OS.Modules.Sqlite;

[DigitalBrain.Contracts.NeuronAlias("sqlite"), DigitalBrain.Contracts.DefaultNeuronType("sqlite")]
public interface ISqlite
{
    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SqliteQueryResult> Query(SqliteQuery query);

    Task<SqliteExecuteResult> Execute(SqliteExecuteCommand command);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SqliteSchema> ReadSchema(ReadSqliteSchema query);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SqliteConnectionInfo> ReadConnection();
}
