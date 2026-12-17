using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class CypherIdentifierValidator
{
    public static IReadOnlyList<string> AllowedLineageTags { get; } = ["SUPERSEDES", "ABOUT"];

    private static readonly HashSet<string> AllowedLineageTagSet =
        new(AllowedLineageTags, StringComparer.Ordinal);

    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "MATCH", "OPTIONAL", "WHERE", "WITH", "RETURN", "MERGE", "CREATE", "DELETE", "DETACH",
        "SET", "REMOVE", "UNWIND", "FOREACH", "CALL", "YIELD", "ORDER", "BY", "SKIP", "LIMIT",
        "UNION", "ALL", "AND", "OR", "NOT", "XOR", "IN", "STARTS", "ENDS", "CONTAINS", "IS",
        "NULL", "TRUE", "FALSE", "CASE", "WHEN", "THEN", "ELSE", "END", "AS", "DISTINCT", "ON",
        "EXISTS", "LOAD", "CSV", "USING", "COMMIT", "DROP", "CONSTRAINT", "UNIQUE", "INDEX",
        "ASC", "DESC",
    };

    public static bool IsValidIdentifier(string? value) => TryValidateIdentifier(value, out _);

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

    public static void ValidateIdentifier(string value, string paramName)
    {
        if (!TryValidateIdentifier(value, out var error))
        {
            throw new ArgumentException(error, paramName);
        }
    }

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

    public static bool IsValidLineageTag(string? value) => TryValidateLineageTag(value, out _);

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

    public static void ValidateLineageTag(string value, string paramName)
    {
        if (!TryValidateLineageTag(value, out var error))
        {
            throw new ArgumentException(error, paramName);
        }
    }

    private static bool IsIdentifierStart(char ch) => char.IsAsciiLetter(ch) || ch == '_';

    private static bool IsIdentifierPart(char ch) => char.IsAsciiLetterOrDigit(ch) || ch == '_';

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
