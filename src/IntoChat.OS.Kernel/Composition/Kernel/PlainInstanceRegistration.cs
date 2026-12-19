using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Brains;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Kernel.Composition;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Storage;
using IntoChatOSNames = IntoChat.OS.Host.Configuration.IntoChatOSNames;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Kernel.Composition.Kernel;

internal sealed class PlainInstanceRegistration(IServiceProvider services, IGrainFactory grains) : IIncomingGrainCallFilter
{
    private static readonly ConcurrentDictionary<string, string?> StateNames = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<(string Contract, string Method, int Arity), bool> ReadOnly = new();
    private readonly ConditionalWeakTable<object, Known> _known = new();

    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (context.Grain is not INeuronHost || context.Request.GetArgumentCount() == 0 || context.Request.GetArgument(0) is not RuntimeInvocation call)
        { await context.Invoke(); return; }
        if (context.InterfaceMethod.DeclaringType == typeof(INeuronHost) && context.InterfaceMethod.Name == nameof(INeuronHost.IsInterleaved))
        { await context.Invoke(); return; }
        try { await context.Invoke(); }
        catch
        {
            await RegisterAsync(context, call);
            throw;
        }
        await RegisterAsync(context, call);
    }

    private async Task RegisterAsync(IIncomingGrainCallContext context, RuntimeInvocation call)
    {
        if (IsReadOnly(call) || !DigitalBrain.NeuronId.TryParse(context.TargetId.Key.ToString()!, out var id)) { return; }
        if (string.Equals(id.Type, "ai.memory-entry", StringComparison.Ordinal)) { return; }
        if (StateNameOf(id.Type) is not { } stateName) { return; }
        var fullKey = id.FullKey();
        if (BrainKey.ScopeOf(fullKey) is not { } brain) { return; }
        if (services.GetKeyedService<IGrainStorage>(IntoChatOSNames.ClusterGrainStorage) is not { } store) { return; }
        var state = new GrainState<JsonElement>();
        await store.ReadStateAsync(stateName, context.TargetId, state);
        var known = _known.GetOrCreateValue(context.Grain);
        if (known.Exists == state.RecordExists) { return; }
        var directory = grains.GetGrain<IInstanceDirectory>(InstanceDirectoryKey.Of(brain, id.Type));
        var creator = services.GetService<DigitalBrain.Access.ICallerAmbient>()?.Current?.For?.Principal;
        var wasKnown = known.Exists is not null;
        await services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().AsKernel(id.Brain, async () =>
        {
            if (state.RecordExists) { await directory.Register(fullKey, creator); }
            else if (wasKnown) { await directory.Retire(fullKey); }
            return true;
        });
        known.Exists = state.RecordExists;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "[Neuron] classes are preserved by AotPreservationGenerator across all Kernel and module assemblies.")]
    internal static string? StateNameOf(string type) => StateNames.GetOrAdd(type, static name =>
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(assembly => !assembly.IsDynamic))
        {
            Type[] candidates;
            try { candidates = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException error) { candidates = [.. error.Types.OfType<Type>()]; }
            foreach (var candidate in candidates)
            {
                if (!candidate.IsClass || candidate.GetCustomAttribute<DigitalBrain.Neurons.NeuronAttribute>(inherit: false) is not { } neuron
                    || !string.Equals(neuron.Type, name, StringComparison.Ordinal)) { continue; }
                return candidate.IsDefined(typeof(DigitalBrain.Neurons.StatelessNeuronAttribute), inherit: false) ? null : neuron.State ?? "state";
            }
        }
        return null;
    });

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces and methods are preserved by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Neuron contract interfaces and methods are preserved by AotPreservationGenerator.")]
    private static bool IsReadOnly(RuntimeInvocation call) => ReadOnly.GetOrAdd((call.Contract, call.Method, call.Arguments.Length), static key => IsReadOnlyCore(key));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces and methods are preserved by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Neuron contract interfaces and methods are preserved by AotPreservationGenerator.")]
    private static bool IsReadOnlyCore((string Contract, string Method, int Arity) key)
    {
        if (KernelInvocationSink.ContractOf(key.Contract) is not { } contract) { return false; }
        var method = new[] { contract }.Concat(contract.GetInterfaces()).SelectMany(face => face.GetMethods())
            .FirstOrDefault(candidate => candidate.Name == key.Method
                && candidate.GetParameters().Count(parameter => parameter.ParameterType != typeof(CancellationToken)) == key.Arity);
        return method?.IsDefined(typeof(DigitalBrain.Contracts.ReadOnlyCallAttribute), inherit: false) == true;
    }

    private sealed class Known
    {
        public bool? Exists { get; set; }
    }
}
