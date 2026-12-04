using System.Text.Json;
using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Modules.Sqlite;

public sealed class SqliteModuleOptions : IModuleOptions
{
    public string[] AllowedImportRoots { get; set; } = [];
    public string? BrainStorageRoot { get; set; }
    public void Validate() { }
}

internal sealed record SqliteConnectionConfig(string DatabasePath, bool AllowWrite);

internal static class SqliteConnectionConfigParser
{
    public static SqliteConnectionConfig Parse(string credentialValue)
    {
        if (string.IsNullOrWhiteSpace(credentialValue))
        {
            throw new SqliteQueryException("SQLite connection credential is empty.");
        }

        var trimmed = credentialValue.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                var path = root.TryGetProperty("path", out var p) ? p.GetString()
                    : root.TryGetProperty("databasePath", out var dp) ? dp.GetString()
                    : root.TryGetProperty("dataSource", out var ds) ? ds.GetString()
                    : null;
                var allowWrite = root.TryGetProperty("allowWrite", out var aw) && aw.ValueKind == JsonValueKind.True;
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new SqliteQueryException("SQLite JSON credential must contain a 'path' property.");
                }

                return new SqliteConnectionConfig(path, allowWrite);
            }
            catch (JsonException ex)
            {
                throw new SqliteQueryException($"Invalid SQLite JSON credential: {ex.Message}");
            }
        }

        if (trimmed.Contains('=', StringComparison.Ordinal))
        {
            string? path = null;
            var allowWrite = false;
            foreach (var part in trimmed.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var key = part[..eq].Trim();
                var value = part[(eq + 1)..].Trim();
                if (key.Equals("Data Source", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("DataSource", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("Path", StringComparison.OrdinalIgnoreCase))
                {
                    path = value;
                }
                else if (key.Equals("AllowWrite", StringComparison.OrdinalIgnoreCase))
                {
                    allowWrite = bool.TryParse(value, out var parsed) && parsed;
                }
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                return new SqliteConnectionConfig(path, allowWrite);
            }
        }

        return new SqliteConnectionConfig(trimmed, AllowWrite: false);
    }
}
