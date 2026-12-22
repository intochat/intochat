using System.Reflection;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Modules;

namespace IntoChat.OS.Host.Modules;

public sealed class ModuleInventory : IContractAssemblySource
{
    public ModuleInventory(IEnumerable<ModuleDescriptor> modules, IReadOnlyList<ModuleStatus>? statuses = null)
    {
        ArgumentNullException.ThrowIfNull(modules);
        Modules = Array.AsReadOnly(modules.ToArray());
        Statuses = statuses ?? Array.AsReadOnly(Modules.Select(static module => new ModuleStatus(module.Id, ModuleState.Active, null)).ToArray());
        Types = Array.AsReadOnly(Modules.Select(static module => module.ModuleType).ToArray());
    }

    public IReadOnlyList<ModuleDescriptor> Modules { get; }
    public IReadOnlyList<Type> Types { get; }
    public IReadOnlyList<ModuleStatus> Statuses { get; }

    public IReadOnlyList<Assembly> ContractAssemblies()
        => [.. new[] { typeof(IntoChat.OS.Brains.IBrain).Assembly, ConnectionContracts() }
            .OfType<Assembly>()
            .Concat(Modules.Select(static module => module.ContractsAssembly).OfType<Assembly>())
            .Distinct()];

    public IReadOnlyList<Assembly> ModuleAssemblies()
        => [.. Modules.Select(static module => module.ModuleType.Assembly).Distinct()];

    private static Assembly ConnectionContracts() => typeof(ModuleInventory).Assembly;

    public ModuleDescriptor? Declaring(Assembly contracts)
        => Modules.FirstOrDefault(module => module.ContractsAssembly == contracts || module.ModuleType.Assembly == contracts);

    public ConnectorDefinition[] DeclaredConnectors()
        => [.. Modules.SelectMany(static module => module.Connectors)];
}
