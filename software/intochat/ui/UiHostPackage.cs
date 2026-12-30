using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Compute;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Software.UI.Internal.Shell;
using IntoChat.Software.UI.Internal.Shell.Screens;
using IntoChat.Software.UI.Internal.Shell.Workspace;
using IntoChat.Software.UI.Runtime.Views;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Software.UI.Runtime.Shell.Usage;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software.UI.Contracts;
using IntoChat.Sdk.UI.Screens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.UI;

[SoftwarePackage("intochat", "ui", "1.0.0")]
public sealed class UiHostPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "ui");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(UiHostPackage),
        ContractsAssembly = typeof(IScreen).Assembly,
        NeuronTypes = [typeof(ScreenView), typeof(ScreenViewport), typeof(UsageApp), typeof(CommandCenterScreen), typeof(ScreenDirectory), typeof(WorkspaceShell)],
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
        RuntimeProtocol.Register(UiShellJsonContext.Default);
        RegisterBuiltInScreens();
        ShellHosting.ConfigureServices(services, configuration);
        services.AddHttpClient("intochat.cloud.billing", static client => client.Timeout = TimeSpan.FromSeconds(10));
        services.TryAddSingleton<ICloudBillingClient, HttpCloudBillingClient>();
        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(ShellHosting.MapEndpoints);
    }

    private static void RegisterBuiltInScreens()
    {
        RegisterScreen(typeof(UsageApp), static () => UsageApp.Bundle);
        RegisterScreen(typeof(CommandCenterScreen), static () => CommandCenterScreen.Bundle);
    }

    private static void RegisterScreen(Type screenType, Func<SoftwareAppPackage> bundleFactory)
    {
        ScreenPackageRegistry.Register(screenType, bundleFactory);
        ScreenOperationsCatalog.RegisterScreenType(screenType);
    }
}
