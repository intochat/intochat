using IntoChat.Contracts;
using Orleans;

namespace IntoChat.UI.Host.Contracts.WorkspaceApps;

[GenerateSerializer, Alias("intochat.data-studio.query-result")]
public sealed record DataStudioQueryResult(
    [property: Id(0)] string Sql,
    [property: Id(1)] string[] Columns,
    [property: Id(2)] string[][] Rows,
    [property: Id(3)] string? Error = null);

[GenerateSerializer, Alias("intochat.data-studio.sqlite-header")]
public sealed record SqliteHeaderInfo(
    [property: Id(0)] bool IsValidSqlite,
    [property: Id(1)] int PageSize,
    [property: Id(2)] int FileFormatWriteVersion,
    [property: Id(3)] int FileFormatReadVersion,
    [property: Id(4)] string Summary);

[NeuronAlias("data.studio"), DefaultNeuronType("data.studio"), DefaultNeuronKey("default")]
public interface IDataStudio : IGrainWithStringKey
{
    Task<DataStudioQueryResult> Query(string sql, CancellationToken ct = default);

    Task<string[]> ListTables(CancellationToken ct = default);

    Task ImportCsv(string tableName, string csvContent, CancellationToken ct = default);

    Task<SqliteHeaderInfo> InspectSqliteHeader(byte[] headerBytes, CancellationToken ct = default);
}
