using System.Text;

namespace IntoChat.Sdk.Data;

public sealed record SqlMaskOptions(
    bool AllowBacktick = false,
    bool AllowBackslashEscapeInQuotes = false,
    bool RejectBackslashOutsideQuotes = false,
    bool RejectHash = false,
    bool RejectDollarExceptPositionalParam = false,
    bool PreserveDoubleQuotedIdentifierText = false,
    bool PreserveBacktickIdentifierText = false,
    bool RejectSlashSlashComment = false);

public static class SqlReadOnlyGuard
{
    private static readonly string[] ForbiddenTokens =
    [
        "INSERT", "UPDATE", "DELETE", "DROP", "ALTER", "CREATE", "TRUNCATE",
        "COPY", "ATTACH", "DETACH", "VACUUM", "REINDEX", "GRANT", "REVOKE",
    ];

    public static void EnsureReadOnly(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        var trimmed = sql.Trim().TrimEnd(';');
        if (trimmed.Contains(';'))
        {
            throw new InvalidOperationException("Multi-statement SQL is forbidden on read-only queries.");
        }

        foreach (var token in trimmed.Split([' ', '\t', '\r', '\n', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Array.Exists(ForbiddenTokens, f => string.Equals(f, token, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Write/DDL SQL keyword '{token}' is forbidden on read-only queries.");
            }
        }
    }

    public static string MaskSqlSyntax(string sql, SqlMaskOptions options, string reason)
    {
        var syntax = new StringBuilder(sql.Length);
        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (IsQuoteChar(c, options.AllowBacktick))
            {
                i = AppendMaskedQuoted(sql, i, c, options, reason, syntax);
                continue;
            }

            if (IsForbiddenOutsideQuote(sql, i, c, options))
            {
                throw new ArgumentException(reason, nameof(sql));
            }

            syntax.Append(c);
        }

        return syntax.ToString();
    }

    private static bool IsQuoteChar(char c, bool allowBacktick)
        => c == '\'' || c == '"' || (allowBacktick && c == '`');

    private static bool IsForbiddenOutsideQuote(string sql, int i, char c, SqlMaskOptions options)
    {
        if (c == ';') { return true; }
        if (options.RejectHash && c == '#') { return true; }
        if (options.RejectBackslashOutsideQuotes && c == '\\') { return true; }
        if (c == '$' && !(options.RejectDollarExceptPositionalParam && i + 1 < sql.Length && char.IsAsciiDigit(sql[i + 1])))
        {
            if (options.RejectDollarExceptPositionalParam || options.RejectHash) { return true; }
        }

        if (options.RejectSlashSlashComment && i + 1 < sql.Length && c == '/' && sql[i + 1] == '/') { return true; }
        return i + 1 < sql.Length && ((c == '-' && sql[i + 1] == '-') || (c == '/' && sql[i + 1] == '*'));
    }

    private static int AppendMaskedQuoted(
        string sql, int start, char quote, SqlMaskOptions options, string reason, StringBuilder syntax)
    {
        var preserve = (quote == '"' && options.PreserveDoubleQuotedIdentifierText) || (quote == '`' && options.PreserveBacktickIdentifierText);
        var quoted = preserve ? new StringBuilder() : null;
        var index = start;
        var closed = false;
        while (++index < sql.Length)
        {
            var c = sql[index];
            if (c == '\\')
            {
                if (!options.AllowBackslashEscapeInQuotes) { throw new ArgumentException(reason, nameof(sql)); }
                if (index + 1 < sql.Length) { index++; }
                continue;
            }

            if (c == quote)
            {
                if (index + 1 < sql.Length && sql[index + 1] == quote) { quoted?.Append(quote); index++; continue; }
                closed = true;
                break;
            }

            quoted?.Append(c);
        }

        if (!closed) { throw new ArgumentException(reason, nameof(sql)); }
        syntax.Append(' ').Append(quoted is not null ? quoted.ToString() : "?").Append(' ');
        return index;
    }
}

public static class CypherReadOnlyGuard
{
    private static readonly string[] ForbiddenTokens =
    [
        "CREATE", "MERGE", "DELETE", "DETACH", "SET", "REMOVE", "DROP", "LOAD", "FOREACH",
    ];

    public static void EnsureReadOnly(string cypher)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        foreach (var token in cypher.Split([' ', '\t', '\r', '\n', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Array.Exists(ForbiddenTokens, f => string.Equals(f, token, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Write Cypher keyword '{token}' is forbidden on QueryReadAsync.");
            }
        }
    }
}
