using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Sdk.Sandbox.Apps;

public static class AppToolName
{
    private const int MaxToolNameLength = 64;

    public static string For(string app, string operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        var rawApp = app.StartsWith("app.", StringComparison.OrdinalIgnoreCase)
            ? app["app.".Length..]
            : app.StartsWith("apps/", StringComparison.OrdinalIgnoreCase) ? app["apps/".Length..] : app;
        var appSnake = ToSnakeCase(rawApp);
        var opSnake = ToSnakeCase(operation);
        var combined = appSnake.Length == 0 ? opSnake : opSnake.Length == 0 ? appSnake : appSnake + "_" + opSnake;
        if (combined.Length <= MaxToolNameLength) { return combined; }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(combined));
        return combined[..57] + "_" + Convert.ToHexStringLower(hash.AsSpan(0, 3));
    }

    private static string ToSnakeCase(string raw)
    {
        var sb = new StringBuilder(raw.Length + 4);
        var prevUnderscore = true;
        for (var i = 0; i < raw.Length; i++)
        {
            AppendSnakeChar(sb, raw, i, ref prevUnderscore);
        }
        while (sb.Length > 0 && sb[^1] == '_') { sb.Length--; }
        return sb.ToString();
    }

    private static void AppendSnakeChar(StringBuilder sb, string raw, int index, ref bool prevUnderscore)
    {
        var c = raw[index];
        if (!char.IsAsciiLetterOrDigit(c))
        {
            if (!prevUnderscore) { _ = sb.Append('_'); prevUnderscore = true; }
            return;
        }
        if (char.IsAsciiLetterUpper(c))
        {
            var prevLowerOrDigit = index > 0 && (char.IsAsciiLetterLower(raw[index - 1]) || char.IsAsciiDigit(raw[index - 1]));
            var nextLower = index + 1 < raw.Length && char.IsAsciiLetterLower(raw[index + 1]);
            var prevUpper = index > 0 && char.IsAsciiLetterUpper(raw[index - 1]);
            if (!prevUnderscore && (prevLowerOrDigit || (prevUpper && nextLower))) { _ = sb.Append('_'); }
            _ = sb.Append(char.ToLowerInvariant(c));
        }
        else { _ = sb.Append(c); }
        prevUnderscore = false;
    }
}
