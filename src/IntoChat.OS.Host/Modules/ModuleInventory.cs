using System.Reflection;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Runtime.Http.Surface;

namespace IntoChat.OS.Host.Modules;

public sealed class ModuleInventory : IContractAssemblySource
{
    public ModuleInventory(IEnumerable<OsModule> modules, IReadOnlyList<ModuleStatus>? statuses = null)
    {
        ArgumentNullException.ThrowIfNull(modules);
        Modules = Array.AsReadOnly(modules.ToArray());
        Statuses = statuses ?? Array.AsReadOnly(Modules.Select(static module => new ModuleStatus(module.Id, ModuleState.Active, null)).ToArray());
        Types = Array.AsReadOnly(Modules.Select(static module => module.Type).ToArray());
    }

    public IReadOnlyList<OsModule> Modules { get; }
    public IReadOnlyList<Type> Types { get; }

    public IReadOnlyList<ModuleStatus> Statuses { get; }

    public IReadOnlyList<Assembly> ContractAssemblies()
        => [.. new[] { typeof(DigitalBrain.Brains.IBrain).Assembly, ConnectionContracts() }
            .OfType<Assembly>()
            .Concat(Modules.Select(static module => module.Contracts).OfType<Assembly>())
            .Distinct()];

    private static Assembly ConnectionContracts() => typeof(ModuleInventory).Assembly;

    public OsModule? Declaring(Assembly contracts) => Modules.FirstOrDefault(module => module.Contracts == contracts);

    public ConnectorDefinition[] DeclaredConnectors()
    {
        var list = new List<ConnectorDefinition>();
        foreach (var module in Modules)
        {
            list.AddRange(ConnectorDefinition.DeclaredBy(module.Type));
        }

        return [.. list];
    }
}
