using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed record MemoryArchivePage(
    long NextCursor,
    int RowCount,
    bool HasMore,
    MemoryBatchItem[] Items,
    MemoryEntity[] Entities,
    MemoryLink[] Links);

internal interface IMemoryArchiveSource
{
    string Id { get; }
    string Noun { get; }
    string DefaultOwnerId { get; }
    int PageSize { get; }
    bool CanImport(SqliteSchema schema);
    Task<int> CountAsync(SqliteArchive sql, SqliteSchema schema, CancellationToken ct);
    Task PrepareAsync(IRelateGraph? graph, CancellationToken ct) => Task.CompletedTask;
    Task<MemoryArchivePage> ReadPageAsync(SqliteArchive sql, SqliteSchema schema, IRelateGraph? graph, long afterCursor, CancellationToken ct);

    async IAsyncEnumerable<MemoryArchivePage> ReadPagesAsync(
        SqliteArchive sql,
        SqliteSchema schema,
        IRelateGraph? graph,
        long afterCursor,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var cursor = afterCursor;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = await ReadPageAsync(sql, schema, graph, cursor, ct).ConfigureAwait(false);
            yield return page;
            if (page.RowCount <= 0 || !page.HasMore)
            {
                yield break;
            }

            cursor = page.NextCursor;
        }
    }

    protected static void UpsertPerson(IDictionary<string, MemoryEntity> entities, MemoryParticipantRef person)
        => entities[$"Person:{person.Key}"] = new("Person", "key", person.Key, new Dictionary<string, object?> { ["name"] = person.Name, ["email"] = person.Email });
}
