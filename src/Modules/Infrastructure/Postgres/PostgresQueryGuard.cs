using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Infrastructure.Common;

namespace IntoChat.OS.Modules.Postgres;

internal static partial class PostgresQueryGuard
{
    public const string Reason = "Use one read-only PostgreSQL SELECT (or WITH … SELECT). Writes, session control, comments and statement separators are not allowed.";

    private static readonly SqlMaskOptions MaskOptions = new(
        AllowBacktick: false,
        AllowBackslashEscapeInQuotes: false,
        RejectBackslashOutsideQuotes: true,
        RejectDollarExceptPositionalParam: true,
        PreserveDoubleQuotedIdentifierText: true);

    public static string Normalize(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > 20_000) { throw new ArgumentException(Reason, nameof(sql)); }
        sql = sql.Trim();
        if (sql.EndsWith(';')) { sql = sql[..^1].TrimEnd(); }
        var syntax = SqlReadOnlyGuard.MaskSqlSyntax(sql, MaskOptions, Reason);
        if (!ReadStatement().IsMatch(syntax) || Forbidden().IsMatch(syntax)) { throw new ArgumentException(Reason, nameof(sql)); }
        return sql;
    }

    [GeneratedRegex(@"\A\s*(?:SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReadStatement();

    [GeneratedRegex(@"\b(?:INSERT|UPDATE|DELETE|MERGE|ALTER|DROP|CREATE|TRUNCATE|GRANT|REVOKE|COPY|CALL|DO|EXECUTE|PREPARE|SET|RESET|INTO|LOCK|COMMIT|ROLLBACK|VACUUM|ANALYZE|LISTEN|NOTIFY)\b|\b(?:set_config|nextval|setval|pg_[a-z_]+|dblink[a-z_]*|lo_[a-z_]+)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();
}
