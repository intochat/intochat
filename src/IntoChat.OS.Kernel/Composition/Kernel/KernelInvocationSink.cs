using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using Orleans.Runtime;

namespace IntoChat.OS.Kernel.Composition.Kernel;

// The os side's calls into DigitalBrain plain neurons (06-08): every call goes to the runtime host grain of the [Neuron] class of
// the target's type, carrying the caller's neuron id in the runtime's provenance slot (RequestContext "db.caller", which host
// grains read as Context.Caller). The kernel composition owns it (IPlainNeurons, IPlainSignals).
public sealed class KernelInvocationSink(
    IGrainFactory grains,
    string caller,
    Func<NeuronId, RuntimeInvocation, Task>? streamAccess = null,
    EdgeAuthority? edge = null,
    IHostedNeuronTypes? types = null) : IInvocationSink
{
    public const string CallerKey = "db.caller";

    private static readonly ConcurrentDictionary<string, Type> Contracts = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string?> HostTypes = new(StringComparer.Ordinal);

    private readonly OrleansNeuronDispatcher _dispatcher = new(grains, types);

    public static KernelInvocationSink For(IServiceProvider services, string caller)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IGrainFactory>(services),
            caller,
            edge: services.GetService(typeof(EdgeAuthority)) as EdgeAuthority,
            types: services.GetService(typeof(IHostedNeuronTypes)) as IHostedNeuronTypes);
    }

    internal static void Register(Type contract) => Contracts.TryAdd(NeuronProxy.ContractName(contract), contract);

    public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken) =>
        DispatchAsync(target, call, static (resolved, stamped, ct) =>
            OrleansNeuronDispatcher.InvokeAsync(resolved, stamped, continueOnCapturedContext: true, cancellationToken: ct), cancellationToken);

    public Task Post(NeuronId target, RuntimeInvocation call) =>
        DispatchAsync<JsonElement?>(target, call, static async (resolved, stamped, _) =>
        {
            await OrleansNeuronDispatcher.PostAsync(resolved, stamped, continueOnCapturedContext: true).ConfigureAwait(false);
            return null;
        }, CancellationToken.None);

    private async Task<T> DispatchAsync<T>(
        NeuronId target,
        RuntimeInvocation call,
        Func<ResolvedNeuronHost, RuntimeInvocation, CancellationToken, Task<T>> send,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var _ = edge?.EnterInProcess();
        var resolved = await ResolveHostAsync(target, cancellationToken).ConfigureAwait(true);
        Stamp();
        return await send(resolved, Stamped(call), cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var _ = edge?.EnterInProcess();
        Stamp();
        if (streamAccess is not null) { await streamAccess(target, call).ConfigureAwait(true); }
        var resolved = await ResolveHostAsync(target, cancellationToken).ConfigureAwait(true);
        await foreach (var item in resolved.Host.Stream(Stamped(call), cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(true)) { yield return item; }
    }

    internal static Type? ContractOf(string name)
    {
        if (Contracts.TryGetValue(name, out var known)) { return known; }
        var found = DigitalBrain.Runtime.Http.Surface.LoadedContracts.TryFindInterface(name);
        if (found is not null) { Contracts.TryAdd(name, found); }
        return found;
    }

    private ValueTask<ResolvedNeuronHost> ResolveHostAsync(NeuronId target, CancellationToken cancellationToken)
        => _dispatcher.ResolveAsync(
            target,
            requireHosted: true,
            localHostTypeLookup: HostTypeOf,
            continueOnCapturedContext: true,
            cancellationToken: cancellationToken);

    internal static string? HostTypeOfLoaded(string type) => HostTypeOf(type);

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "[Neuron] classes are preserved by AotPreservationGenerator across all Kernel and module assemblies.")]
    private static string? HostTypeOf(string type) => HostTypes.GetOrAdd(type, static name =>
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(static a => !a.IsDynamic))
        {
            Type[] loaded;
            try { loaded = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException error) { loaded = [.. error.Types.OfType<Type>()]; }
            foreach (var candidate in loaded)
            {
                if (!candidate.IsAbstract && typeof(Neuron).IsAssignableFrom(candidate)
                    && candidate.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type == name)
                {
                    return OrleansNeuronDispatcher.HostGrainTypeOf(candidate);
                }
            }
        }
        return null;
    });

    private RuntimeInvocation Stamped(RuntimeInvocation call) => string.Equals(call.Behavior, caller, StringComparison.Ordinal) ? call : call with { Behavior = caller };

    private void Stamp() => RequestContext.Set(CallerKey, caller);
}
