using System.ComponentModel.DataAnnotations;
using IntoChat.Invocation;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Tasks.Contracts;
using IntoChat.Software.Tasks.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Tasks;

public sealed class TasksOptions
{
    [Range(1, 5000)]
    public int MaxTasksPerBoard { get; set; } = 500;
}

[OptionsValidator]
internal sealed partial class TasksOptionsValidator : IValidateOptions<TasksOptions>;

[SoftwarePackage("intochat", "tasks", "1.0.0")]
public sealed class TasksSoftware : ISoftware<TasksOptions, TasksOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "tasks");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(TasksSoftware),
        NeuronTypes = [typeof(TaskLedger), typeof(TasksScreen)],
        ContractsAssembly = typeof(ITasks).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Tasks",
        Description = "Persistent Kanban and lifecycle task ledger with PersonOnly ask gates and StorageRef artifacts.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["tasks@1"],
    };

    public static void BindOptions(TasksOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(TasksScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(TasksScreen), static () => TasksScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(TasksScreen));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, TasksSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, TasksToolContributor>());
    }
}
