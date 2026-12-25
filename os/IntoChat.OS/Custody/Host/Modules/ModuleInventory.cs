using System.Reflection;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Host.Http.Surface;
using IntoChat.Software;

namespace IntoChat.Host.Modules;

public sealed class ModuleInventory : IContractAssemblySource
{
    public ModuleInventory(IEnumerable<SoftwareDescriptor> modules, IReadOnlyList<ModuleStatus>? statuses = null)
    {
        ArgumentNullException.ThrowIfNull(modules);
        Modules = Array.AsReadOnly(modules.ToArray());
        Statuses = statuses ?? Array.AsReadOnly(Modules.Select(static module => new ModuleStatus(module.Id, ModuleState.Active, null)).ToArray());
        Types = Array.AsReadOnly(Modules.Select(static module => module.SoftwareType).OfType<Type>().ToArray());
    }

    public IReadOnlyList<SoftwareDescriptor> Modules { get; }
    public IReadOnlyList<Type> Types { get; }
    public IReadOnlyList<ModuleStatus> Statuses { get; }

    public IReadOnlyList<Assembly> ContractAssemblies()
        => [.. new[]
            {
                typeof(IBrainLifecycle).Assembly,
                typeof(IntoChat.Capabilities.Secrets.ISecrets).Assembly,
                typeof(IntoChat.Capabilities.Connections.IConnection).Assembly,
                typeof(IntoChat.Modules.Apps.IFriends).Assembly,
                typeof(IntoChat.Modules.Devices.Link.IDeviceLink).Assembly,
                typeof(IntoChat.Capabilities.Storage.IStorage).Assembly,
                typeof(IntoChat.Capabilities.Tools.ITool).Assembly,
                typeof(IntoChat.Sdk.IBrainNotifications).Assembly,
                typeof(IntoChat.Modules.Apps.Scripts.IScriptCursor).Assembly,
                typeof(IntoChat.Modules.AI.Models.ModelCard).Assembly,
                ConnectionContracts(),
            }
            .OfType<Assembly>()
            .Concat(Modules.Select(static module => module.ContractsAssembly).OfType<Assembly>())
            .Distinct()];

    public IReadOnlyList<Assembly> ModuleAssemblies()
        => [.. Modules.Select(static module => module.SoftwareType?.Assembly).OfType<Assembly>().Distinct()];

    private static Assembly ConnectionContracts() => typeof(ModuleInventory).Assembly;

    public SoftwareDescriptor? Declaring(Assembly contracts)
        => Modules.FirstOrDefault(module => module.ContractsAssembly == contracts || module.SoftwareType?.Assembly == contracts);

    public SoftwareDescriptor? DeclaringType(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        foreach (var module in Modules)
        {
            foreach (var connector in module.Connectors)
            {
                if (connector.Neurons.Contains(type) || connector.Signals.Contains(type))
                {
                    return module;
                }
            }
        }

        return Declaring(type.Assembly);
    }

    public ConnectorDefinition[] DeclaredConnectors()
        => [.. Modules.SelectMany(static module => module.Connectors)];
}
