using IntoChat.Apps.WorkspaceApps;
using IntoChat.Marketplace.Contracts;
using IntoChat.Software;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Markdraw;

[SoftwarePackage("intochat", "markdraw", "1.0.0")]
public sealed class MarkdrawPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "markdraw");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(MarkdrawPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IMarkdrawCanvas).Assembly,
        Title = "IntoChat Markdraw",
        Description = "Stateful vector diagram canvas for architecture sketches.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ScreenPackageRegistry.Register(typeof(MarkdrawApp), static () => MarkdrawApp.Bundle);
    }
}
