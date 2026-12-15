using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

// Admission is the grant filter's: Settings reaches this neuron through its shipped Run grant on apps.installed-modules/{brain}/*.
[DigitalBrain.Neurons.Neuron("apps.installed-modules")]
internal sealed partial class InstalledModulesNeuron(ILogger<InstalledModulesNeuron> logger) : DigitalBrain.Neurons.Neuron, IInstalledModules
{
    public Task<InstalledModule[]> List() => Task.FromResult(ListModules(logger));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "[Module] classes and public manifests are preserved by AotPreservationGenerator and HostModuleComposer registrations.")]
    internal static InstalledModule[] ListModules(ILogger? logger = null)
    {
        var log = logger ?? NullLogger<InstalledModulesNeuron>.Instance;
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
                LogAssemblyTypesFailed(log, error, assembly.FullName ?? assembly.GetName().Name ?? string.Empty);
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
                    LogModuleAttributeFailed(log, error, type.FullName ?? type.Name);
                    continue;
                }
                if (!typeof(DigitalBrain.Modules.Module).IsAssignableFrom(type)) { continue; }
                DigitalBrain.Modules.ModuleManifest manifest;
                try { manifest = DigitalBrain.Modules.ModuleManifest.Of(type); }
                catch (Exception error) when (error is InvalidOperationException or InvalidDataException)
                {
                    LogModuleManifestFailed(log, error, type.FullName ?? type.Name);
                    continue;
                }
                var capabilities = string.Join(", ", manifest.Provides.Select(id => id.ToString()).Order(StringComparer.Ordinal));
                rows.Add(new(manifest.Id ?? type.Name, type.Name, capabilities));
            }
        }
        return [.. rows.OrderBy(row => row.Id, StringComparer.Ordinal).ThenBy(row => row.Name, StringComparer.Ordinal)];
    }

    internal static string Json() => System.Text.Encoding.UTF8.GetString(DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(ListModules(), typeof(InstalledModule[])));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed enumerating types in assembly '{AssemblyName}'.")]
    private static partial void LogAssemblyTypesFailed(ILogger logger, Exception error, string assemblyName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not inspect ModuleAttribute on '{TypeName}'.")]
    private static partial void LogModuleAttributeFailed(ILogger logger, Exception error, string typeName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read ModuleManifest for '{TypeName}'.")]
    private static partial void LogModuleManifestFailed(ILogger logger, Exception error, string typeName);
}
