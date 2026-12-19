using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;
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
        if (string.IsNullOrWhiteSpace(credentialValue)) { throw new SqliteQueryException("SQLite connection credential is empty."); }
        var trimmed = credentialValue.Trim();
        if (trimmed.StartsWith('{')) { return ParseJson(trimmed); }
        if (trimmed.Contains('=', StringComparison.Ordinal) && TryParseKeyValue(trimmed, out var config)) { return config; }
        return new SqliteConnectionConfig(trimmed, AllowWrite: false);
    }

    private static SqliteConnectionConfig ParseJson(string trimmed)
    {
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            var path = root.TryGetProperty("path", out var p) ? p.GetString()
                : root.TryGetProperty("databasePath", out var dp) ? dp.GetString()
                : root.TryGetProperty("dataSource", out var ds) ? ds.GetString() : null;
            var allowWrite = root.TryGetProperty("allowWrite", out var aw) && aw.ValueKind == JsonValueKind.True;
            if (string.IsNullOrWhiteSpace(path)) { throw new SqliteQueryException("SQLite JSON credential must contain a 'path' property."); }
            return new SqliteConnectionConfig(path, allowWrite);
        }
        catch (JsonException ex) { throw new SqliteQueryException($"Invalid SQLite JSON credential: {ex.Message}"); }
    }

    private static bool TryParseKeyValue(string trimmed, out SqliteConnectionConfig config)
    {
        string? path = null;
        var allowWrite = false;
        foreach (var part in trimmed.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) { continue; }
            var key = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (key.Equals("Data Source", StringComparison.OrdinalIgnoreCase)
                || key.Equals("DataSource", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Path", StringComparison.OrdinalIgnoreCase))
            {
                path = value;
            }
            else if (key.Equals("AllowWrite", StringComparison.OrdinalIgnoreCase))
            {
                allowWrite = bool.TryParse(value, out var parsed) && parsed;
            }
        }
        config = string.IsNullOrWhiteSpace(path) ? default! : new SqliteConnectionConfig(path, allowWrite);
        return !string.IsNullOrWhiteSpace(path);
    }
}

internal static class SqlitePathGuard
{
    private static readonly string[] AllowedExtensions = [".sqlite", ".db", ".sqlite3"];

    public static string ValidateAndCanonicalize(string rawPath, IReadOnlyList<string> allowedRoots)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) { throw new UnauthorizedAccessException("SQLite database path is required."); }
        var trimmed = rawPath.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("UNC and device paths are not permitted for SQLite connections.");
        }
        var extension = Path.GetExtension(trimmed);
        if (!AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"SQLite file must have one of the allowed extensions ({string.Join(", ", AllowedExtensions)}).");
        }
        if (allowedRoots is null || allowedRoots.Count == 0) { throw new UnauthorizedAccessException("No allowed SQLite roots are configured."); }
        return ResolveUnderAllowedRoots(trimmed, allowedRoots);
    }

    private static string ResolveUnderAllowedRoots(string trimmed, IReadOnlyList<string> allowedRoots)
    {
        var fullCandidate = Path.GetFullPath(trimmed);
        foreach (var root in allowedRoots.Where(static r => !string.IsNullOrWhiteSpace(r)))
        {
            var canonicalRoot = Path.GetFullPath(root);
            var relative = Path.GetRelativePath(canonicalRoot, fullCandidate);
            if (!Path.IsPathRooted(relative) && PathConfinement.TryNormalizeRelative(relative, out var normalized))
            {
                return PathConfinement.ResolveUnder(canonicalRoot, normalized, refuseLinks: true);
            }
        }
        throw new UnauthorizedAccessException($"SQLite path '{Path.GetFileName(fullCandidate)}' is outside all allowed brain and import roots.");
    }
}
