using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Notifications;
using IntoChat.Software.Settings.Internal.Preferences;
using IntoChat.Software.Settings.Internal.Settings;
using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Settings;

[SoftwarePackage("intochat", "settings", "1.0.0")]
public sealed class SettingsPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "settings");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(SettingsPackage),
        NeuronTypes =
        [
            typeof(NotificationsInbox),
            typeof(SettingsApp),
            typeof(UserSettings),
            typeof(UserProfile),
            typeof(Internal.Preferences.AppearancePreferences),
            typeof(Companion),
        ],
        ContractsAssembly = typeof(SettingsPackage).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat Settings",
        Description = "Native settings application for AI providers, local models, software overrides, notifications, and appearance.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        ProvidedCapabilities = ["settings@1"],
        Hosting = new SoftwareHosting(
            ResourceName: "settings",
            OptionsSection: SoftwareConfiguration.Section(PackageId)),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        IntoChat.Invocation.RuntimeProtocol.Register(IntoChat.Software.Settings.Notifications.InfrastructureJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(SettingsApp), static () => SettingsApp.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(SettingsApp));
        _ = services.AddOptions<NotificationsOptions>()
            .BindConfiguration($"{SoftwareConfiguration.Section(PackageId)}:Notifications")
            .Validate(static options => options.MaxItems > 0, "Notifications MaxItems must be positive.")
            .ValidateOnStart();
        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(NotificationsEndpoints.Map);
    }
}
