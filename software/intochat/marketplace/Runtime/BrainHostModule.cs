using System.Runtime.CompilerServices;
using IntoChat.Apps;
using IntoChat.Browser;
using IntoChat.Chat;
using IntoChat.CiRunners;
using IntoChat.Host.Observability;
using IntoChat.Host.Runtime;
using IntoChat.Modules;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Media;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Options;
using IntoChat.Modules.Passenger;
using IntoChat.Modules.Web;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.BrainHost;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class BrainHostModule : ISoftware
{
    public const string ManifestName = "brain-host";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(BrainHostModule),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(BrainHostModule).Assembly,
        Needs =
        [
            Need.HttpClient(WebHosting.ManifestName, requestsPerMinute: 60),
            Need.HttpClient(PassengerBinary.HttpClientName, requestsPerMinute: 10),
        ],
        Integrations = [.. AIModule.Integrations, .. WebHosting.Integrations],
        Connectors = [.. AIModule.Connectors, .. WebHosting.Connectors],
        Screens =
        [
            new(typeof(IntoChat.Software.IntoChat.Chat.ChatScreen), "app.chat", ChatDefaults.AppName, "Chat", "Chat with @Ino, friends, DMs, encrypted rooms, and voice/video calls.", "message-square", "Social", 1, 0, false, static () => IntoChat.Software.IntoChat.Chat.ChatScreen.Bundle),
            new(typeof(IntoChat.Apps.DevUI.DevUiApp), "app.devui", "devui", "DevUI", "", "terminal", "Developer", null, 1, false, static () => IntoChat.Apps.DevUI.DevUiApp.Bundle),
            new(typeof(IntoChat.Apps.Gallery.GalleryApp), "app.gallery", "gallery", "UI Kit", "", "layout-grid", "Developer", null, 0, false, static () => IntoChat.Apps.Gallery.GalleryApp.Bundle),
            new(typeof(IntoChat.Modules.Linear.Screens.LinearApp), "app.linear", "linear", "Linear", "", "list-checks", "Business", null, 0, false, static () => IntoChat.Modules.Linear.Screens.LinearApp.Bundle),
            new(typeof(IntoChat.Apps.Marketplace.MarketplaceApp), "app.marketplace", "marketplace", "Marketplace", "", "store", "Workspace", 3, 0, false, static () => IntoChat.Apps.Marketplace.MarketplaceApp.Bundle),
            new(typeof(IntoChat.Apps.MediaGallery.MediaGalleryApp), "app.media", "media", "Gallery", "", "image", "Workspace", null, 1, false, static () => IntoChat.Apps.MediaGallery.MediaGalleryApp.Bundle),
            new(typeof(IntoChat.Apps.Settings.SettingsApp), "app.settings", "settings", "Settings", "", "settings", "System", 5, 0, false, static () => IntoChat.Apps.Settings.SettingsApp.Bundle),
            new(typeof(IntoChat.Apps.Tasks.TasksApp), "app.tasks", "tasks", "Tasks", "", "tasks", "Workspace", null, 0, false, static () => IntoChat.Apps.Tasks.TasksApp.Bundle),
            new(typeof(IntoChat.Apps.Usage.UsageApp), "app.usage", "usage", "Usage", "", "wallet", "System", null, 0, false, static () => IntoChat.Apps.Usage.UsageApp.Bundle),
        ],
        SubModuleIds =
        [
            AIModule.ModuleName,
            DevicesHosting.ManifestName,
            MediaModule.ManifestName,
            WorkspaceModule.ManifestName,
            ShellModule.ManifestName,
            WebHosting.ManifestName,
            CiRunnersModule.ManifestName,
            BrowserModule.ManifestName,
            PassengerHosting.ManifestName,
            "apps", "flutter", "ui", "os-apps",
        ],
        Settings =
        [
            Setting.Of<AiRuntimeOptions>(AiRuntimeOptions.Section),
            Setting.Of<DevicesOptions>(ModuleConfiguration.ModuleOptionsSection(DevicesHosting.ManifestName)),
            Setting.Of<AppsOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("apps"))),
            Setting.Of<WebModuleOptions>(ModuleConfiguration.ModuleOptionsSection(WebHosting.ManifestName)),
            Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName)),
        ],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(sp =>
        {
            var home = sp.GetService<IntoChat.Host.Strategies.SovereignHome>()
                ?? IntoChat.Host.Strategies.SovereignHome.Resolve(configuration);
            return new LocalFlightRecorder(Path.Combine(home.RootPath, "logs"));
        });
        services.TryAddSingleton<SignalCircuitBreaker>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBrainTopologySeed>(ChatTopologySeed.Shared));

        AIModule.ConfigureServices(services, configuration);
        MediaModule.ConfigureServices(services, configuration);
        WorkspaceModule.ConfigureServices(services, configuration);
        ShellModule.ConfigureServices(services, configuration);
        if (ModuleConfiguration.IsEnabled(configuration, WebHosting.ManifestName)) { WebHosting.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, CiRunnersModule.ManifestName)) { CiRunnersModule.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, BrowserModule.ManifestName)) { BrowserModule.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, PassengerHosting.ManifestName)) { PassengerHosting.ConfigureServices(services, configuration); }
    }

    [ModuleInitializer]
    internal static void RegisterBuiltInScreens()
    {
        FeatureCatalog.RegisterDescriptor(Descriptor);
        DefaultBrainTopologyInitializer.RegisterDefaultSeed(ChatTopologySeed.Shared);
    }
}
