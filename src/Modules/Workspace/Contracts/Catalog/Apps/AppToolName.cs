using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.Apps;

// The assistant-tool name of an app operation: stable, lowercase, underscore-separated, stripping any leading "app." prefix.
public static class AppToolName
{
    private const int MaxToolNameLength = 64;

    public static string For(string app, string operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);

        var rawApp = app.StartsWith("app.", StringComparison.OrdinalIgnoreCase)
            ? app["app.".Length..]
            : app.StartsWith("apps/", StringComparison.OrdinalIgnoreCase)
                ? app["apps/".Length..]
                : app;
        var appSnake = ToSnakeCase(rawApp);
        var opSnake = ToSnakeCase(operation);
        var combined = appSnake.Length == 0
            ? opSnake
            : opSnake.Length == 0
                ? appSnake
                : appSnake + "_" + opSnake;

        if (combined.Length <= MaxToolNameLength)
        {
            return combined;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(combined));
        var suffix = Convert.ToHexStringLower(hash.AsSpan(0, 3));
        return combined[..57] + "_" + suffix;
    }

    private static string ToSnakeCase(string raw)
    {
        var sb = new StringBuilder(raw.Length + 4);
        var prevUnderscore = true;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (char.IsAsciiLetterOrDigit(c))
            {
                if (char.IsAsciiLetterUpper(c))
                {
                    var prevIsLowerOrDigit = i > 0 && (char.IsAsciiLetterLower(raw[i - 1]) || char.IsAsciiDigit(raw[i - 1]));
                    var nextIsLower = i + 1 < raw.Length && char.IsAsciiLetterLower(raw[i + 1]);
                    var prevIsUpper = i > 0 && char.IsAsciiLetterUpper(raw[i - 1]);
                    if (!prevUnderscore && (prevIsLowerOrDigit || (prevIsUpper && nextIsLower)))
                    {
                        sb.Append('_');
                    }

                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append(c);
                }

                prevUnderscore = false;
            }
            else if (!prevUnderscore)
            {
                sb.Append('_');
                prevUnderscore = true;
            }
        }

        while (sb.Length > 0 && sb[^1] == '_')
        {
            sb.Length--;
        }

        return sb.ToString();
    }
}
