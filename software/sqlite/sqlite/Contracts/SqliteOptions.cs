namespace IntoChat.Sqlite;

public sealed class SqliteOptions
{
    public bool Enabled { get; set; } = true;
    public string? DatabasePath { get; set; }
}
