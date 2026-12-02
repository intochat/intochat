namespace IntoChat.OS.Modules.Apps;

// Whether an installed app is the program the OS ships under that name: shipped from a trusted
// publisher, recorded under the same name, and not edited since. An app that only bears the name
// (a person's own, a copy from another brain, an edited fork) is not, and gets no OS authority.
public static class ShippedApps
{
    // The publisher the OS ships its own apps as; hosts may trust more (OsAppsOptions.TrustedPublishers).
    public const string Publisher = "os";

    // The keys of shipped apps that code outside the app itself has to name; each app class exposes its own as AppName.
    public const string Settings = "settings";
    public const string PhotoCraft = "photocraft";
    public const string FilmCraft = "filmcraft";
    public const string CreativeStudio = "creative-studio";
    public const string Marketplace = "marketplace";
    public const string Friends = "friends";
    public const string Creator = "creator";
    public const string Ino = "ino";

    // The OS's own services: the desktop shows none of them as a window.
    public static readonly IReadOnlySet<string> Services = new HashSet<string>(["desktop"], StringComparer.Ordinal);

    // What the OS runs on, which Remove refuses: its services, Settings, Marketplace, Friends, Ino and Creator.
    public static readonly IReadOnlySet<string> Roots = new HashSet<string>([.. Services, Settings, Ino, Creator, Marketplace, Friends], StringComparer.Ordinal);

    // The units a circle brain is born with: emptied as built-in legacy units are removed.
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
