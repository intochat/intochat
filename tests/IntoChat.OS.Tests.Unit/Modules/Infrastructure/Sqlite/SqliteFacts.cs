using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.Sqlite.Tests.Unit;

public sealed class SqliteFacts : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly SqliteProvider _provider = new();

    public SqliteFacts()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "intochat-sqlite-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "sample.sqlite");
        SeedDatabase(_dbPath);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best-effort cleanup */ }
    }

    private static void SeedDatabase(string path)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL
            );
            CREATE TABLE notes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                user_id INTEGER NOT NULL REFERENCES users(id),
                title TEXT NOT NULL
            );
            CREATE INDEX idx_notes_user_id ON notes(user_id);
            INSERT INTO users (name) VALUES ('Alice'), ('Bob');
            INSERT INTO notes (user_id, title) VALUES (1, 'Note 1'), (1, 'Note 2'), (2, 'Note 3');
            """;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task SqliteSchemaQueriesReadOnlyGuardPathConfinementAndWrites()
    {
        await ReadSchema_And_ParameterizedQuery_WithPagination_Works();
        foreach (var bad in new[]
        {
            "ATTACH DATABASE '/tmp/x.db' AS x",
            "SELECT load_extension('evil.so')",
            "SELECT 1; DROP TABLE users",
            "INSERT INTO users (name) VALUES ('Mallory')",
            "DELETE FROM users",
            "PRAGMA writable_schema = ON",
            "SELECT 1 -- comment",
        })
        {
            Assert.Throws<ArgumentException>(() => SqliteQueryGuard.NormalizeReadOnly(bad));
        }
        SqliteQueryGuard_AllowsValidSelectAndWith();
        SqlitePathGuard_RejectsTraversalUncAndOutsideRoots();
        await Execute_SucceedsWhenWriteAllowed_AndConfigParserRespectsAllowWrite();
    }

    private async Task ReadSchema_And_ParameterizedQuery_WithPagination_Works()
    {
        var schema = await _provider.ReadSchemaAsync(_dbPath, table: null, CancellationToken.None);
        Assert.Equal("sample.sqlite", schema.Database);
        Assert.Equal(2, schema.Tables.Count);

        var notesTable = Assert.Single(schema.Tables, t => t.Name == "notes");
        Assert.Equal(3, notesTable.ApproximateRows);
        Assert.Contains(notesTable.Columns, c => c.Name == "title" && !c.Nullable);
        var fk = Assert.Single(notesTable.ForeignKeys);
        Assert.Equal("user_id", fk.FromColumn);
        Assert.Equal("users", fk.ToTable);
        Assert.Equal("id", fk.ToColumn);
        Assert.Contains(notesTable.Indexes, i => i.Name == "idx_notes_user_id" && i.Columns.Contains("user_id"));

        var page = await _provider.QueryAsync(
            _dbPath,
            "SELECT title FROM notes WHERE user_id = @uid ORDER BY id",
            maxRows: 1,
            [new SqliteParameter("uid", "1")],
            CancellationToken.None);

        Assert.Single(page.Rows);
        Assert.True(page.Truncated);
        Assert.Equal("\"Note 1\"", page.Rows[0][0]);

        var ping = await _provider.PingAsync(_dbPath, allowWrite: false, CancellationToken.None);
        Assert.True(ping.Connected);
        Assert.True(ping.ReadOnly);
        Assert.NotNull(ping.SqliteVersion);
        Assert.True(ping.FileSizeBytes > 0);
    }

    private static void SqliteQueryGuard_AllowsValidSelectAndWith()
    {
        Assert.Equal("SELECT id, name FROM users WHERE id = @id",
            SqliteQueryGuard.NormalizeReadOnly("  SELECT id, name FROM users WHERE id = @id;  "));
        Assert.StartsWith("WITH cte AS",
            SqliteQueryGuard.NormalizeReadOnly("WITH cte AS (SELECT 1 AS n) SELECT * FROM cte"));
    }

    private void SqlitePathGuard_RejectsTraversalUncAndOutsideRoots()
    {
        var allowed = new[] { _tempDir };

        // Valid path inside allowed root
        var canonical = SqlitePathGuard.ValidateAndCanonicalize(_dbPath, allowed);
        Assert.Equal(Path.GetFullPath(_dbPath), canonical);

        // Path traversal
        Assert.Throws<UnauthorizedAccessException>(() =>
            SqlitePathGuard.ValidateAndCanonicalize(Path.Combine(_tempDir, "..", "outside.sqlite"), allowed));

        // UNC path
        Assert.Throws<UnauthorizedAccessException>(() =>
            SqlitePathGuard.ValidateAndCanonicalize(@"\\server\share\db.sqlite", allowed));

        // Outside allowed root
        var otherPath = Path.Combine(Path.GetTempPath(), "other.sqlite");
        Assert.Throws<UnauthorizedAccessException>(() =>
            SqlitePathGuard.ValidateAndCanonicalize(otherPath, allowed));

        // Disallowed extension
        Assert.Throws<UnauthorizedAccessException>(() =>
            SqlitePathGuard.ValidateAndCanonicalize(Path.Combine(_tempDir, "secret.txt"), allowed));
    }

    private async Task Execute_SucceedsWhenWriteAllowed_AndConfigParserRespectsAllowWrite()
    {
        var readOnlyCfg = SqliteConnectionConfigParser.Parse(_dbPath);
        Assert.False(readOnlyCfg.AllowWrite);

        var rwCfg = SqliteConnectionConfigParser.Parse($$"""{"path":"{{_dbPath.Replace("\\", "\\\\")}}","allowWrite":true}""");
        Assert.True(rwCfg.AllowWrite);
        Assert.Equal(_dbPath, rwCfg.DatabasePath);

        var execSql = SqliteQueryGuard.NormalizeWrite("INSERT INTO users (name) VALUES (@name)");
        var execResult = await _provider.ExecuteAsync(
            _dbPath,
            execSql,
            [new SqliteParameter("name", "Charlie")],
            CancellationToken.None);

        Assert.Equal(1, execResult.RowsAffected);
        Assert.True(execResult.LastInsertRowId >= 3);

        var verify = await _provider.QueryAsync(
            _dbPath,
            "SELECT name FROM users WHERE name = @name",
            maxRows: 10,
            [new SqliteParameter("name", "Charlie")],
            CancellationToken.None);
        Assert.Single(verify.Rows);
        Assert.Equal("\"Charlie\"", verify.Rows[0][0]);
    }
}
