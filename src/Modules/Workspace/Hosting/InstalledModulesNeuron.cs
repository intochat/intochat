using System.Text;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[Neuron("apps.installed-modules")]
internal sealed class InstalledModulesNeuron : DigitalBrain.Neurons.Neuron, IInstalledModules
{
    public Task<InstalledModule[]> List() => Task.FromResult(ListModules());

    internal static InstalledModule[] ListModules(ILogger? _ = null)
    {
        var rows = new Dictionary<string, InstalledModule>(StringComparer.Ordinal);
        AddKnownModule(rows, AppsModule.ManifestName, nameof(AppsModule), AppsModule.Manifest);
        AddKnownModule(rows, DevBoxModule.ManifestName, nameof(DevBoxModule), DevBoxModule.Manifest);
        foreach (var component in ComponentManifests.All)
        {
            var id = component.Id.Value;
            if (!rows.ContainsKey(id))
            {
                var caps = string.Join(", ", component.Provides.Select(static p => p.ToString()).Order(StringComparer.Ordinal));
                var title = string.IsNullOrWhiteSpace(component.Face?.Title) ? id : component.Face.Title;
                rows[id] = new(id, title, caps);
            }
        }
        return [.. rows.Values.OrderBy(static r => r.Id, StringComparer.Ordinal).ThenBy(static r => r.Name, StringComparer.Ordinal)];
    }

    internal static string Json()
        => Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(ListModules(), typeof(InstalledModule[])));

    private static void AddKnownModule(Dictionary<string, InstalledModule> rows, string id, string name, ModuleManifest manifest)
    {
        var capabilities = string.Join(", ", manifest.Provides.Select(static p => p.ToString()).Order(StringComparer.Ordinal));
        rows[id] = new(manifest.Id ?? id, name, capabilities);
    }
}
