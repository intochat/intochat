using System.Runtime.CompilerServices;
using IntoChat.Muncly.Screens;
using IntoChat.OS.Apps.Codebase;
using IntoChat.OS.Apps.DevUI;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.MediaGallery;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Apps.Usage;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Linear.Screens;

namespace IntoChat.OS.Apps;

internal static class ShippedShellAppBundles
{
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register()
#pragma warning restore CA2255
    {
        CompiledAppBundles.Register(typeof(CodebaseSessionScreen), static () => CodebaseSessionScreen.Bundle);
        CompiledAppBundles.Register(typeof(DevUiApp), static () => DevUiApp.Bundle);
        CompiledAppBundles.Register(typeof(GalleryApp), static () => GalleryApp.Bundle);
        CompiledAppBundles.Register(typeof(LinearApp), static () => LinearApp.Bundle);
        CompiledAppBundles.Register(typeof(MarketplaceApp), static () => MarketplaceApp.Bundle);
        CompiledAppBundles.Register(typeof(MediaGalleryApp), static () => MediaGalleryApp.Bundle);
        CompiledAppBundles.Register(typeof(MunclyApp), static () => MunclyApp.Bundle);
        CompiledAppBundles.Register(typeof(SettingsApp), static () => SettingsApp.Bundle);
        CompiledAppBundles.Register(typeof(TasksApp), static () => TasksApp.Bundle);
        CompiledAppBundles.Register(typeof(UsageApp), static () => UsageApp.Bundle);
    }
}
