using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

public static class BuiltInSoftware
{
    public const string Publisher = "os";

    public const string Settings = "settings";
    public const string PhotoCraft = "photocraft";
    public const string FilmCraft = "filmcraft";
    public const string Marketplace = "marketplace";
    public const string Creator = "creator";
    public const string Desktop = "desktop";
    public const string Ino = "ino";

    public static readonly IReadOnlySet<string> Services = new HashSet<string>(StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> Roots = new HashSet<string>([.. Services, Settings, Ino, Creator, Marketplace], StringComparer.Ordinal);

    public static readonly IReadOnlyList<string> CircleUnits = [];

    public static bool Is(AppSnapshot app, string name) => Is(app, name, [Publisher]);

    public static bool Is(AppSnapshot app, string name, IEnumerable<string> trustedPublishers)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Manifest.Title.Length > 0 && !app.Edited
            && app.Origin is { Source: AppSource.Shipped } origin && origin.Name == name
            && trustedPublishers.Contains(origin.Publisher, StringComparer.Ordinal);
    }
}
