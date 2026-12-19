using System.Text;

namespace DigitalBrain.Contracts;

internal static class ToolSchemaNaming
{
    private static readonly char[] AliasSeparators = ['.', '-'];

    public static string BuildToolName(string alias, string methodName)
    {
        var snakeSegments = alias.Split(AliasSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(ToSnakeCase)
            .Where(static s => s.Length > 0)
            .ToList();
        var methodSnake = ToSnakeCase(methodName);
        if (methodSnake.Length > 0 && (snakeSegments.Count == 0 || !string.Equals(snakeSegments[^1], methodSnake, StringComparison.Ordinal)))
        {
            snakeSegments.Add(methodSnake);
        }
        return string.Join("_", snakeSegments);
    }

    private static string ToSnakeCase(string input)
    {
        if (string.IsNullOrEmpty(input)) { return string.Empty; }
        var sb = new StringBuilder(input.Length + 4);
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (char.IsUpper(ch))
            {
                if (i > 0 && (char.IsLower(input[i - 1]) || (i + 1 < input.Length && char.IsLower(input[i + 1])))) { sb.Append('_'); }
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (char.IsLetterOrDigit(ch)) { sb.Append(ch); }
            else if (sb.Length > 0 && sb[^1] != '_') { sb.Append('_'); }
        }
        return sb.ToString().Trim('_');
    }
}
