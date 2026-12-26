using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Sdk.Sandbox.Apps;

public static class AppConsent
{
    public static string Of(AppRequirements? requires)
    {
        var text = "s:" + Joined(requires?.SemanticTypes) + "\nc:" + Joined(requires?.Connectors) + "\nx:" + Joined(requires?.Secrets)
            + (requires?.Capabilities is { Length: > 0 } capabilities ? "\nk:" + Joined(capabilities) : "");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static AppRequirements Added(AppRequirements? from, AppRequirements? to)
        => new(Except(to?.SemanticTypes, from?.SemanticTypes), Except(to?.Connectors, from?.Connectors), Except(to?.Secrets, from?.Secrets),
            Except(to?.Capabilities, from?.Capabilities));

    public static bool IsEmpty(AppRequirements? requires)
        => requires is null || (requires.SemanticTypes ?? []).Length + (requires.Connectors ?? []).Length + (requires.Secrets ?? []).Length
            + (requires.Capabilities ?? []).Length == 0;

    private static string Joined(string[]? ids) => string.Join(",", (ids ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    private static string[] Except(string[]? to, string[]? from)
        => [.. (to ?? []).Except(from ?? [], StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
