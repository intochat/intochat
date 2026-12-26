namespace Sqlite.Software.Sqlite.Contracts;

public sealed class SqliteOptions
{
    public bool Enabled { get; set; } = true;
    public string? DatabasePath { get; set; }
}
