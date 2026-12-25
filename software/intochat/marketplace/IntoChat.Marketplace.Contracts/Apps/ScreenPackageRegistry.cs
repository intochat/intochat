using System.Collections.Concurrent;
using IntoChat.Modules.Apps;

namespace IntoChat.Marketplace.Contracts;

/// <summary>
/// Contract-level registry for compiled software screens so standalone <see cref="IntoChat.Software.ISoftware"/>
/// packages can register their screens without referencing the <c>IntoChat.Marketplace</c> implementation assembly.
/// </summary>
public static class ScreenPackageRegistry
{
    private static readonly ConcurrentDictionary<Type, Func<SoftwareAppPackage>> RegisteredScreens = new();

    public static IReadOnlyDictionary<Type, Func<SoftwareAppPackage>> Registered => RegisteredScreens;

    public static void Register(Type screenType, Func<SoftwareAppPackage> bundleFactory)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        ArgumentNullException.ThrowIfNull(bundleFactory);
        RegisteredScreens[screenType] = bundleFactory;
    }
}
