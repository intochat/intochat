using IntoChat.Apps.WorkspaceApps;
using IntoChat.Marketplace.Contracts;
using IntoChat.Software;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.DataStudio;

[SoftwarePackage("intochat", "data-studio", "1.0.0")]
public sealed class DataStudioPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "data-studio");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(DataStudioPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IDataStudio).Assembly,
        Title = "IntoChat Data Studio",
        Description = "Zero-Docker SQL query workbench, CSV importer, and SQLite header inspector.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ScreenPackageRegistry.Register(typeof(DataStudioApp), static () => DataStudioApp.Bundle);
    }
}
