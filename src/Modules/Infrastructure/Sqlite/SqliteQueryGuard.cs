using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Sqlite;

internal static partial class SqliteQueryGuard
{
    public const string ReadOnlyReason =
        "Use a single read-only SQLite SELECT (or WITH ... SELECT). Comments, multi-statement batches, ATTACH/DETACH, LOAD_EXTENSION, PRAGMA, and writes are not allowed.";

    public const string WriteReason =
        "Execute only allows a single parameterized INSERT, UPDATE, DELETE, REPLACE, or CREATE TABLE statement. Comments, multi-statement batches, ATTACH/DETACH, LOAD_EXTENSION, and PRAGMA are not allowed.";

    public static string Normalize(string sql) => NormalizeReadOnly(sql);

    public static string NormalizeReadOnly(string sql)
    {
        var (trimmed, syntax) = Prepare(sql, ReadOnlyReason);
        if (!ReadStatement().IsMatch(syntax) || ForbiddenReadOnly().IsMatch(syntax))
        {
            throw new ArgumentException(ReadOnlyReason, nameof(sql));
        }

        return trimmed;
    }

    public static string NormalizeWrite(string sql)
    {
        var (trimmed, syntax) = Prepare(sql, WriteReason);
        if (!WriteStatement().IsMatch(syntax) || ForbiddenWrite().IsMatch(syntax))
        {
            throw new ArgumentException(WriteReason, nameof(sql));
        }

        return trimmed;
    }

    private static (string Trimmed, string Syntax) Prepare(string sql, string reason)
    {
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > 20_000)
        {
            throw new ArgumentException(reason, nameof(sql));
        }

        var trimmed = sql.Trim();
        if (trimmed.EndsWith(';'))
        {
            trimmed = trimmed[..^1].TrimEnd();
        }

        var syntax = MaskQuoted(trimmed, reason);
        return (trimmed, syntax);
    }

    internal static string MaskQuoted(string sql, string reason)
    {
        var syntax = new StringBuilder(sql.Length);
        for (var index = 0; index < sql.Length; index++)
        {
            var character = sql[index];
            if (character is '\'' or '"' or '`')
            {
                var identifier = character is '"' or '`';
                var closed = false;
                var quoted = new StringBuilder();
                while (++index < sql.Length)
                {
                    if (sql[index] == character)
                    {
                        if (index + 1 < sql.Length && sql[index + 1] == character)
                        {
                            quoted.Append(character);
                            index++;
                            continue;
                        }

                        closed = true;
                        break;
                    }

                    quoted.Append(sql[index]);
                }

                if (!closed)
                {
                    throw new ArgumentException(reason, nameof(sql));
                }

                syntax.Append(' ').Append(identifier ? quoted.ToString() : "?").Append(' ');
            }
            else if (character == ';')
            {
                throw new ArgumentException(reason, nameof(sql));
            }
            else if (index + 1 < sql.Length &&
                     ((character == '-' && sql[index + 1] == '-') ||
                      (character == '/' && sql[index + 1] == '*')))
            {
                throw new ArgumentException(reason, nameof(sql));
            }
            else
            {
                syntax.Append(character);
            }
        }

        return syntax.ToString();
    }

    [GeneratedRegex(@"\A\s*(?:SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReadStatement();

    [GeneratedRegex(@"\A\s*(?:INSERT|UPDATE|DELETE|REPLACE|CREATE\s+(?:TEMP\s+|TEMPORARY\s+)?TABLE)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WriteStatement();

    [GeneratedRegex(@"\b(?:INSERT|UPDATE|DELETE|REPLACE|ALTER|DROP|CREATE|ATTACH|DETACH|PRAGMA|VACUUM|REINDEX|BEGIN|COMMIT|ROLLBACK|SAVEPOINT|RELEASE|ANALYZE)\b|\b(?:load_extension|fts3_tokenizer|sqlite_offset|edit|writefile|readfile)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenReadOnly();

    [GeneratedRegex(@"\b(?:ATTACH|DETACH|PRAGMA|VACUUM|REINDEX|DROP|ALTER|BEGIN|COMMIT|ROLLBACK|SAVEPOINT|RELEASE)\b|\b(?:load_extension|fts3_tokenizer|writefile|readfile)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenWrite();
}
