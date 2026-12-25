using IntoChat.Apps.Tasks;
using IntoChat.Marketplace.Contracts;
using IntoChat.Modules.Apps.Tasks;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tasks;

[SoftwarePackage("intochat", "tasks", "1.0.0")]
public sealed class TasksPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "tasks");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(TasksPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(ITasks).Assembly,
        Title = "IntoChat Tasks",
        Description = "Plan and follow workspace tasks across Kanban board, list, and stage stepper.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ScreenPackageRegistry.Register(typeof(TasksApp), static () => TasksApp.Bundle);
    }
}
