using System.Reflection;
using DigitalBrain.Log;
using IntoChat.OS.Host.Logging;

namespace IntoChat.OS.Modules.Apps;

// Admission is the grant filter's: Settings reaches this neuron through its shipped Run grant on apps.installed-modules/{brain}/*.
[DigitalBrain.Neurons.Neuron("apps.installed-modules")]
internal sealed class InstalledModulesNeuron : DigitalBrain.Neurons.Neuron, IInstalledModules
{
    public Task<InstalledModule[]> List() => Task.FromResult(ListModules());

    internal static InstalledModule[] ListModules()
    {
        var rows = new List<InstalledModule>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }

            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException error) { types = [.. error.Types.Where(type => type is not null)!]; }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                OsConsoleLog.For<InstalledModulesNeuron>().LogSwallowed(error, $"Failed enumerating types in assembly '{assembly.FullName}'.");
                continue;
            }
            foreach (var type in types)
            {
                if (type is not { IsClass: true, IsAbstract: false } || type.ContainsGenericParameters) { continue; }
                try
                {
                    if (type.GetCustomAttribute<DigitalBrain.Modules.ModuleAttribute>(inherit: false) is null) { continue; }
                }
                catch (FileLoadException error)
                {
                    OsConsoleLog.For<InstalledModulesNeuron>().LogSwallowed(error, $"Could not inspect ModuleAttribute on '{type.FullName}'.");
                    continue;
                }
                if (!typeof(DigitalBrain.Modules.Module).IsAssignableFrom(type)) { continue; }
                DigitalBrain.Modules.ModuleManifest manifest;
                try { manifest = DigitalBrain.Modules.ModuleManifest.Of(type); }
                catch (Exception error) when (error is InvalidOperationException or InvalidDataException)
                {
                    OsConsoleLog.For<InstalledModulesNeuron>().LogSwallowed(error, $"Could not read ModuleManifest for '{type.FullName}'.");
                    continue;
                }
                var capabilities = string.Join(", ", manifest.Provides.Select(id => id.ToString()).Order(StringComparer.Ordinal));
                rows.Add(new(manifest.Id ?? type.Name, type.Name, capabilities));
            }
        }
        return [.. rows.OrderBy(row => row.Id, StringComparer.Ordinal).ThenBy(row => row.Name, StringComparer.Ordinal)];
    }

    internal static string Json() => System.Text.Encoding.UTF8.GetString(DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(ListModules(), typeof(InstalledModule[])));
}
