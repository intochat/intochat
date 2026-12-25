using IntoChat.Apps.DevUI;
using IntoChat.Apps.Gallery;
using IntoChat.Apps.Settings;
using IntoChat.Apps.Usage;
using IntoChat.Apps.WorkspaceApps;
using IntoChat.Marketplace.Contracts;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.UI.Host;

[SoftwarePackage("intochat", "ui", "1.0.0")]
public sealed class UiHostPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "ui");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(UiHostPackage),
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat UI",
        Description = "Primary native desktop, bare-metal DRM, mobile, and WebBundle client UI for IntoChat.OS.",
        Category = SoftwareCategory.System,
        Delivery = SoftwareDeliveryKind.NativeBinary,
        Isolation = SoftwareIsolation.HostTrusted,
        Hosting = new SoftwareHosting(
            ResourceName: "ui",
            OptionsSection: SoftwareConfiguration.Section(SoftwareId),
            WebBundle: new SoftwareWebBundle(
                "https://releases.intochat.io/software/intochat/ui/1.0.0/ui-web.zip",
                StaticPathPrefix: "/"),
            Environment: new Dictionary<string, string>
            {
                ["INTOCHATOS_UI"] = "desk",
                ["INTOCHATOS_CHAT"] = "main",
            }),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RegisterBuiltInScreens();
    }

    private static void RegisterBuiltInScreens()
    {
        RegisterScreen(typeof(SettingsApp), static () => SettingsApp.Bundle);
        RegisterScreen(typeof(GalleryApp), static () => GalleryApp.Bundle);
        RegisterScreen(typeof(UsageApp), static () => UsageApp.Bundle);
        RegisterScreen(typeof(DevUiApp), static () => DevUiApp.Bundle);
        RegisterScreen(typeof(BrowserApp), static () => BrowserApp.Bundle);
        RegisterScreen(typeof(MemoryApp), static () => MemoryApp.Bundle);
    }

    private static void RegisterScreen(Type screenType, Func<SoftwareAppPackage> bundleFactory)
    {
        ScreenPackageRegistry.Register(screenType, bundleFactory);
        ScreenOperationsCatalog.RegisterScreenType(screenType);
    }
}
