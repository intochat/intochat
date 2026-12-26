using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Apps.Usage;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Host.Protocol.Viewport;
using IntoChat.Sdk.UI.Views;
using IntoChat.UI.Protocol.Views;
using IntoChat.UI.Protocol.Viewport;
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
        NeuronTypes = [typeof(ScreenView), typeof(ScreenViewport), typeof(UsageApp)],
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
        RegisterScreen(typeof(UsageApp), static () => UsageApp.Bundle);
    }

    private static void RegisterScreen(Type screenType, Func<SoftwareAppPackage> bundleFactory)
    {
        ScreenPackageRegistry.Register(screenType, bundleFactory);
        ScreenOperationsCatalog.RegisterScreenType(screenType);
    }
}
