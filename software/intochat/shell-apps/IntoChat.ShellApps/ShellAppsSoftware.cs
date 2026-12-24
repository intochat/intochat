using IntoChat.Capabilities;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.ShellApps;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class ShellAppsSoftware : ISoftware<ShellAppsOptions, ShellAppsOptionsValidator>
{
    public const string ManifestName = "shell-apps";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static string? LegacyModuleKey => "apps";

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Shell Apps",
        Description = "Marketplace/Workspace behavior host, Browser, MediaGallery, Calls, Settings, and generic Shell adapters.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(ShellAppsSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IBehaviorHost).Assembly,
        Provides = [new CapabilityId("shell-apps", 1)],
        ProvidedCapabilities =
        [
            "shell.behaviors",
            "shell.marketplace",
            "shell.browser",
            "shell.gallery",
            "shell.calls",
            "shell.settings",
        ],
    };

    public static void BindOptions(ShellAppsOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IBehaviorGrantPort, InMemoryBehaviorGrantPort>();
        services.TryAddSingleton<IShellAppRegistry, DefaultShellAppRegistry>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, ShellAppsSettingsContributor>());
    }
}
