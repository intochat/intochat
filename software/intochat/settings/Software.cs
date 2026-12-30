using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Compute;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Software.Settings.Internal.Preferences;
using IntoChat.Software.Settings.Internal.Storage;
using IntoChat.Software.Settings.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
            typeof(SettingsScreen),
            typeof(SecureVaultWindowScreen),
            typeof(OnboardingScreen),
            typeof(GeneralSettingsScreen),
            typeof(AiProvidersScreen),
            typeof(ConnectionsScreen),
            typeof(AppearanceScreen),
            typeof(CompanionSettingsScreen),
            typeof(UserSettings),
            typeof(UserProfile),
            typeof(Internal.Preferences.AppearancePreferences),
            typeof(Companion),
        ],
        ContractsAssembly = typeof(SettingsPackage).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat Settings",
        Description = "Native settings application for AI smart routing, connections, notifications, and appearance.",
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

        RuntimeProtocol.Register(InfrastructureJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(SettingsScreen), static () => SettingsScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(SettingsScreen));
        ScreenPackageRegistry.Register(typeof(SecureVaultWindowScreen), static () => SecureVaultWindowScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(SecureVaultWindowScreen));
        ScreenPackageRegistry.Register(typeof(OnboardingScreen), static () => OnboardingScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(OnboardingScreen));
        _ = services.AddOptions<NotificationsOptions>()
            .BindConfiguration($"{SoftwareConfiguration.Section(PackageId)}:Notifications")
            .Validate(static options => options.MaxItems > 0, "Notifications MaxItems must be positive.")
            .ValidateOnStart();
        services.AddSingleton<BackupExportQueue>();
        services.AddHostedService<BackupExportWorker>();
        services.AddHttpClient("intochat.cloud.billing", static client => client.Timeout = TimeSpan.FromSeconds(10));
        services.TryAddSingleton<ICloudBillingClient, HttpCloudBillingClient>();
        services.AddNeuronProxies();
        _ = services.AddModuleEndpoints(NotificationsEndpoints.Map);
    }
}
