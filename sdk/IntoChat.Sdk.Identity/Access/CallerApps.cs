using IntoChat.Sdk.Identity;
namespace IntoChat.Sdk.Identity.Access;

public static class CallerApps
{
    public const string Assistant = "assistant";
    public const string Cli = "cli";
}

public static class ActingApp
{
    public const string HeaderName = "X-IntoChat-App";

    public static bool IsEdgeApp(string? key) => string.Equals(key, CallerApps.Cli, StringComparison.Ordinal)
        || (key is { Length: > 7 } && key.StartsWith("script.", StringComparison.Ordinal) && key.Skip(7).All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.'));
}
