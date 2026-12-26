using IntoChat.Capabilities;
namespace IntoChat.Sdk.Identity.Access;

public static class AppPrincipal
{
    public const string Prefix = "app:";

    public static string Id(string appKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);
        return Prefix + appKey;
    }

    public static bool IsApp(string? principalId) => principalId is { Length: > 4 } && principalId.StartsWith(Prefix, StringComparison.Ordinal);

    public static string? AppKeyOf(string? principalId) => IsApp(principalId) ? principalId![Prefix.Length..] : null;
}
