using IntoChat.AI.Agents.Tools;
using IntoChat.Apps.Settings;
using IntoChat.Host.Http.Surface;
using IntoChat.Marketplace.Contracts;
using IntoChat.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Settings;

[SoftwarePackage("intochat", "settings", "1.0.0")]
public sealed class SettingsPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "settings");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(SettingsPackage),
        NeuronTypes = [typeof(NotificationsInbox), typeof(SettingsApp)],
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

        IntoChat.Invocation.RuntimeProtocol.Register(IntoChat.InfrastructureJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(SettingsApp), static () => SettingsApp.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(SettingsApp));
        _ = services.AddOptions<NotificationsOptions>()
            .BindConfiguration($"{SoftwareConfiguration.Section(PackageId)}:Notifications")
            .Validate(static options => options.MaxItems > 0, "Notifications MaxItems must be positive.")
            .ValidateOnStart();
        _ = services.AddModuleEndpoints(NotificationsEndpoints.Map);
    }
}
