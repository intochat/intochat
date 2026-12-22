using System.Text;
using IntoChat.Host.Modules;
using IntoChat.Invocation;
using IntoChat.Modules;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

[Neuron("apps.installed-modules")]
internal sealed class InstalledModulesNeuron(ModuleInventory? inventory = null) : IntoChat.Neurons.Neuron, IInstalledModules
{
    public Task<InstalledModule[]> List() => Task.FromResult(ListModules(inventory?.Modules));

    internal static InstalledModule[] ListModules(IEnumerable<ModuleDescriptor>? modules = null, ILogger? _ = null)
    {
        var rows = new Dictionary<string, InstalledModule>(StringComparer.Ordinal);
        foreach (var descriptor in modules ?? [IntoChat.BrainHost.BrainHostModule.Descriptor])
        {
            AddModule(rows, descriptor);
        }

        if (!rows.ContainsKey("apps"))
        {
            rows["apps"] = new("apps", nameof(WorkspaceModule), string.Empty);
        }

        return [.. rows.Values.OrderBy(static r => r.Id, StringComparer.Ordinal).ThenBy(static r => r.Name, StringComparer.Ordinal)];
    }

    internal static string Json(IEnumerable<ModuleDescriptor>? modules = null)
        => Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(ListModules(modules), typeof(InstalledModule[])));

    private static void AddModule(Dictionary<string, InstalledModule> rows, ModuleDescriptor descriptor)
    {
        var capabilities = string.Join(", ", descriptor.Provides.Select(static p => p.ToString()).Order(StringComparer.Ordinal));
        rows[descriptor.Id.Value] = new(descriptor.Id.Value, descriptor.ModuleType.Name, capabilities);
    }
}
