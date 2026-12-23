using IntoChat.Apps;
using IntoChat.Host.Configuration;
using IntoChat.Host.Observability;
using IntoChat.Host.Runtime;
using IntoChat.Modules;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Media;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Flutter;
using IntoChat.Modules.Options;
using IntoChat.Modules.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.BrainHost;

[Module(ManifestName)]
public sealed class BrainHostModule : IModule
{
    public const string ManifestName = "brain-host";

    public static ModuleDescriptor Descriptor { get; } = new(new ModuleId(ManifestName), typeof(BrainHostModule), ConfigureServices)
    {
        ContractsAssembly = AIModule.Contracts,
        Needs = [Need.HttpClient(WebHosting.ManifestName, requestsPerMinute: 60)],
        Integrations = [.. AIModule.Integrations, .. WebHosting.Integrations],
        Connectors = [.. AIModule.Connectors, .. WebHosting.Connectors],
        Screens =
        [
            new(typeof(IntoChat.Apps.Codebase.CodebaseSessionScreen), "app.codebase", "codebase", "Codebase", "", "folder-tree", "Engineering", null, 0, false, static () => IntoChat.Apps.Codebase.CodebaseSessionScreen.Bundle),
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
            "apps", "flutter", "ui", "os-apps",
        ],
        Settings =
        [
            Setting.Of<AIOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId(AIModule.ModuleName))),
            Setting.Of<DevicesOptions>(ModuleConfiguration.ModuleOptionsSection(DevicesHosting.ManifestName)),
            Setting.Of<AppsOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("apps"))),
            Setting.Of<FlutterModuleOptions>(ModuleConfiguration.ModuleOptionsSection(new ModuleId("flutter"))),
            Setting.Of<WebModuleOptions>(ModuleConfiguration.ModuleOptionsSection(WebHosting.ManifestName)),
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

        AIModule.ConfigureServices(services, configuration);
        MediaModule.ConfigureServices(services, configuration);
        WorkspaceModule.ConfigureServices(services, configuration);
        ShellModule.ConfigureServices(services, configuration);
        if (LocalRunDefaults.IsEnabled(configuration, WebHosting.ManifestName)) { WebHosting.ConfigureServices(services, configuration); }
    }
}
