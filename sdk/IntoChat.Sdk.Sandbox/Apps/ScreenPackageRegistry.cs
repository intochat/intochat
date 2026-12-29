using System.Collections.Concurrent;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;

namespace IntoChat.Sdk.Sandbox.Apps;

/// <summary>
/// Contract-level registry for compiled software screens so standalone <see cref="IntoChat.Software.ISoftware"/>
/// packages can register their screens without referencing the <c>IntoChat.Marketplace</c> implementation assembly.
/// </summary>
public static class ScreenPackageRegistry
{
    private static readonly ConcurrentDictionary<Type, Func<SoftwareAppPackage>> RegisteredScreens = new();
    private static readonly ConcurrentDictionary<string, Func<AppTile>> RegisteredTileFactories = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<Type, Func<SoftwareAppPackage>> Registered => RegisteredScreens;

    public static IReadOnlyDictionary<string, Func<AppTile>> RegisteredTiles => RegisteredTileFactories;

    public static void Register(Type screenType, Func<SoftwareAppPackage> bundleFactory)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        ArgumentNullException.ThrowIfNull(bundleFactory);
        RegisteredScreens[screenType] = bundleFactory;
    }

    public static void RegisterTile(string id, Func<AppTile> tileFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(tileFactory);
        RegisteredTileFactories[id.Trim()] = tileFactory;
    }
}
