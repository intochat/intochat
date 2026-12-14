using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Pure, stateless, deterministic Cypher identifier and lineage-tag validation policy.
/// Single authority for sanitizing identifiers (labels, property keys and relationship types)
/// and validating lineage tags before they are interpolated into a Cypher 25 statement.
/// Contains no DI, no I/O, no locks and no Orleans dependencies; every member is deterministic
/// and never throws on user-supplied input (the <c>Validate*</c> helpers throw only by design).
/// </summary>
internal static class CypherIdentifierValidator
{
    /// <summary>
    /// Relationship types the memory ontology is permitted to emit for lineage traversal.
    /// </summary>
    public static IReadOnlyList<string> AllowedLineageTags { get; } = ["SUPERSEDES", "ABOUT"];

    private static readonly HashSet<string> AllowedLineageTagSet =
        new(AllowedLineageTags, StringComparer.Ordinal);

    // Conservative deny-list of Cypher 25 clause keywords that must never be emitted as bare
    // identifiers. Context-sensitive function/property names (COUNT, NAME, VALUE, TYPE, ...) are
    // intentionally excluded so legitimate labels are not over-rejected.
    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "MATCH", "OPTIONAL", "WHERE", "WITH", "RETURN", "MERGE", "CREATE", "DELETE", "DETACH",
        "SET", "REMOVE", "UNWIND", "FOREACH", "CALL", "YIELD", "ORDER", "BY", "SKIP", "LIMIT",
        "UNION", "ALL", "AND", "OR", "NOT", "XOR", "IN", "STARTS", "ENDS", "CONTAINS", "IS",
        "NULL", "TRUE", "FALSE", "CASE", "WHEN", "THEN", "ELSE", "END", "AS", "DISTINCT", "ON",
        "EXISTS", "LOAD", "CSV", "USING", "COMMIT", "DROP", "CONSTRAINT", "UNIQUE", "INDEX",
        "ASC", "DESC",
    };

    /// <summary>Returns <c>true</c> when <paramref name="value"/> is a safe, bare Cypher identifier.</summary>
    public static bool IsValidIdentifier(string? value) => TryValidateIdentifier(value, out _);

    /// <summary>
    /// Deterministically evaluates <paramref name="value"/> as a bare Cypher identifier.
    /// Never throws on user input; returns <c>false</c> with a human-readable reason on failure.
    /// </summary>
    public static bool TryValidateIdentifier(string? value, out string? error)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Cypher identifier must be non-empty and contain non-whitespace characters.";
            return false;
        }

        if (!IsIdentifierStart(value[0]))
        {
            error = $"Cypher identifier '{value}' must start with an ASCII letter or underscore.";
            return false;
        }

        for (var i = 1; i < value.Length; i++)
        {
            if (!IsIdentifierPart(value[i]))
            {
                error = $"Cypher identifier '{value}' contains an illegal character at index {i}.";
                return false;
            }
        }

        if (ReservedKeywords.Contains(value))
        {
            error = $"Cypher identifier '{value}' is a reserved Cypher keyword.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Validates <paramref name="value"/> as a bare Cypher identifier, throwing on failure.</summary>
    public static void ValidateIdentifier(string value, string paramName)
    {
        if (!TryValidateIdentifier(value, out var error))
        {
            throw new ArgumentException(error, paramName);
        }
    }

    /// <summary>
    /// Returns the canonical, injection-safe representation of <paramref name="value"/>.
    /// Valid bare identifiers are returned unchanged; every other printable value is
    /// deterministically backtick-quoted with embedded backticks doubled. Returns <c>null</c>
    /// for empty/whitespace-only input and for values containing control characters.
    /// Sanitization is idempotent: <c>SanitizeIdentifier(SanitizeIdentifier(x)) == SanitizeIdentifier(x)</c>.
    /// </summary>
    public static string? SanitizeIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (IsValidIdentifier(value) || IsCanonicalQuoted(value))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 2);
        builder.Append('`');
        foreach (var ch in value)
        {
            if (ch == '`')
            {
                builder.Append("``");
            }
            else if (char.IsControl(ch))
            {
                return null;
            }
            else
            {
                builder.Append(ch);
            }
        }

        builder.Append('`');
        return builder.ToString();
    }

    /// <summary>Returns <c>true</c> when <paramref name="value"/> is an allowed lineage tag.</summary>
    public static bool IsValidLineageTag(string? value) => TryValidateLineageTag(value, out _);

    /// <summary>
    /// Deterministically evaluates <paramref name="value"/> as a lineage tag: it must be a valid
    /// Cypher identifier and belong to <see cref="AllowedLineageTags"/>. Never throws on user input.
    /// </summary>
    public static bool TryValidateLineageTag(string? value, out string? error)
    {
        if (!TryValidateIdentifier(value, out var identifierError))
        {
            error = identifierError;
            return false;
        }

        if (!AllowedLineageTagSet.Contains(value!))
        {
            error = $"Lineage tag '{value}' is not one of the allowed lineage tags ({string.Join(", ", AllowedLineageTags)}).";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Validates <paramref name="value"/> as a lineage tag, throwing on failure.</summary>
    public static void ValidateLineageTag(string value, string paramName)
    {
        if (!TryValidateLineageTag(value, out var error))
        {
            throw new ArgumentException(error, paramName);
        }
    }

    private static bool IsIdentifierStart(char ch) => char.IsAsciiLetter(ch) || ch == '_';

    private static bool IsIdentifierPart(char ch) => char.IsAsciiLetterOrDigit(ch) || ch == '_';

    // True when the value is already a canonical backtick-quoted identifier, i.e. wrapped in
    // backticks with every embedded backtick doubled. Guarantees sanitization idempotency.
    private static bool IsCanonicalQuoted(string value)
    {
        var last = value.Length - 1;
        if (last < 1 || value[0] != '`' || value[last] != '`')
        {
            return false;
        }

        var i = 1;
        while (i < last)
        {
            if (value[i] == '`')
            {
                if (i + 1 >= last || value[i + 1] != '`')
                {
                    return false;
                }

                i += 2;
            }
            else
            {
                i++;
            }
        }

        return true;
    }
}
