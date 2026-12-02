using IntoChat.Sdk;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Built-in shareable <see cref="AppPackage"/> automations shipped in the Marketplace.</summary>
internal static class ShippedPackages
{
    public const string Publisher = "into-chat";

    public static IReadOnlyList<AppPackage> All { get; } = [];

    public static AppPackage? Find(string key)
        => All.FirstOrDefault(pkg => string.Equals(pkg.Key, key, StringComparison.OrdinalIgnoreCase));
}
