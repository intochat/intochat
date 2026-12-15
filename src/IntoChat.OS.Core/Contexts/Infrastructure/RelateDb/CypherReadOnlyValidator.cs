using System.Text;

namespace IntoChat.OS.Modules.RelateDb;

/// <summary>
/// Fail-closed Cypher lexical validator for read-only queries: scans tokens outside string literals and comments
/// and rejects mutating clauses, schema changes, administrative procedures, and multi-statement batches.
/// </summary>
internal static class CypherReadOnlyValidator
{
    private static readonly HashSet<string> MutatingKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "CREATE",
        "MERGE",
        "DELETE",
        "DETACH",
        "SET",
        "REMOVE",
        "DROP",
        "ALTER",
        "GRANT",
        "DENY",
        "REVOKE",
        "FOREACH",
        "LOAD",
        "IMPORT",
        "COPY",
        "TERMINATE",
        "PERIODIC",
    };

    private static readonly string[] DisallowedProcedurePrefixes =
    [
        "dbms.",
        "db.create",
        "db.drop",
        "db.index.",
        "apoc.create",
        "apoc.merge",
        "apoc.refactor",
        "apoc.schema",
        "apoc.cypher.doIt",
        "apoc.periodic",
        "apoc.load",
        "apoc.export",
        "apoc.import",
    ];

    public static void EnsureReadOnly(string cypher)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);

        var expectProcedureName = false;
        var procBuilder = new StringBuilder();
        var sawSemicolon = false;
        var i = 0;

        while (i < cypher.Length)
        {
            var ch = cypher[i];

            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            // Single-line comments: // ... or -- ...
            if ((ch == '/' && i + 1 < cypher.Length && cypher[i + 1] == '/')
                || (ch == '-' && i + 1 < cypher.Length && cypher[i + 1] == '-'))
            {
                i += 2;
                while (i < cypher.Length && cypher[i] != '\n') { i++; }
                continue;
            }

            // Block comments: /* ... */
            if (ch == '/' && i + 1 < cypher.Length && cypher[i + 1] == '*')
            {
                i += 2;
                var closed = false;
                while (i + 1 < cypher.Length)
                {
                    if (cypher[i] == '*' && cypher[i + 1] == '/')
                    {
                        i += 2;
                        closed = true;
                        break;
                    }
                    i++;
                }
                if (!closed) { throw new ArgumentException("Unterminated block comment in Cypher query.", nameof(cypher)); }
                continue;
            }

            if (sawSemicolon)
            {
                throw new InvalidOperationException("Read-only Cypher queries cannot contain multiple statements.");
            }

            // String literals: '...' or "..."
            if (ch is '\'' or '"')
            {
                if (expectProcedureName)
                {
                    ValidateProcedure(procBuilder.ToString());
                    expectProcedureName = false;
                    procBuilder.Clear();
                }
                i = SkipQuoted(cypher, i, ch);
                continue;
            }

            // Backtick-quoted identifier: `...`
            if (ch == '`')
            {
                var start = i + 1;
                i = SkipBacktickIdentifier(cypher, i);
                var ident = cypher[start..(i - 1)].Replace("``", "`", StringComparison.Ordinal);
                if (expectProcedureName)
                {
                    procBuilder.Append(ident);
                }
                continue;
            }

            if (ch == ';')
            {
                if (expectProcedureName)
                {
                    ValidateProcedure(procBuilder.ToString());
                    expectProcedureName = false;
                    procBuilder.Clear();
                }
                sawSemicolon = true;
                i++;
                continue;
            }

            if (expectProcedureName)
            {
                if (ch == '.')
                {
                    procBuilder.Append('.');
                    i++;
                    continue;
                }
                if (IsIdentStart(ch))
                {
                    var start = i;
                    i++;
                    while (i < cypher.Length && IsIdentPart(cypher[i])) { i++; }
                    procBuilder.Append(cypher[start..i]);
                    continue;
                }

                ValidateProcedure(procBuilder.ToString());
                expectProcedureName = false;
                procBuilder.Clear();
                // Fall through to inspect the current character (e.g. '(' or '{').
            }

            if (IsIdentStart(ch))
            {
                var prev = PreviousNonWhitespace(cypher, i);
                var start = i;
                i++;
                while (i < cypher.Length && IsIdentPart(cypher[i])) { i++; }
                var token = cypher[start..i];

                // Property accesses (.set), parameter names ($create), and label/rel types (:CREATE) are not clauses.
                var isClausePosition = prev is not '.' and not '$' and not ':';
                if (isClausePosition)
                {
                    if (MutatingKeywords.Contains(token))
                    {
                        throw new InvalidOperationException(
                            $"Read-only Cypher query rejected mutating clause '{token.ToUpperInvariant()}'.");
                    }

                    if (string.Equals(token, "CALL", StringComparison.OrdinalIgnoreCase))
                    {
                        // Allow CALL { ... } subqueries (their inner tokens are still checked); inspect CALL proc(...)
                        var next = NextNonWhitespace(cypher, i);
                        if (next != '{')
                        {
                            expectProcedureName = true;
                            procBuilder.Clear();
                        }
                    }
                }
                continue;
            }

            i++;
        }

        if (expectProcedureName && procBuilder.Length > 0)
        {
            ValidateProcedure(procBuilder.ToString());
        }
    }

    private static void ValidateProcedure(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var normalized = name.Trim();
        foreach (var prefix in DisallowedProcedurePrefixes)
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, prefix.TrimEnd('.'), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Read-only Cypher query rejected disallowed procedure call '{normalized}'.");
            }
        }
    }

    private static int SkipQuoted(string text, int start, char quote)
    {
        var i = start + 1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\')
            {
                i += 2;
                continue;
            }
            if (c == quote)
            {
                if (i + 1 < text.Length && text[i + 1] == quote)
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        throw new ArgumentException("Unterminated string literal in Cypher query.", "cypher");
    }

    private static int SkipBacktickIdentifier(string text, int start)
    {
        var i = start + 1;
        while (i < text.Length)
        {
            if (text[i] == '`')
            {
                if (i + 1 < text.Length && text[i + 1] == '`')
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        throw new ArgumentException("Unterminated backtick identifier in Cypher query.", "cypher");
    }

    private static char PreviousNonWhitespace(string text, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (!char.IsWhiteSpace(text[i])) { return text[i]; }
        }
        return '\0';
    }

    private static char NextNonWhitespace(string text, int index)
    {
        for (var i = index; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i])) { return text[i]; }
        }
        return '\0';
    }

    private static bool IsIdentStart(char ch) => char.IsAsciiLetter(ch) || ch == '_';
    private static bool IsIdentPart(char ch) => char.IsAsciiLetterOrDigit(ch) || ch == '_';
}
