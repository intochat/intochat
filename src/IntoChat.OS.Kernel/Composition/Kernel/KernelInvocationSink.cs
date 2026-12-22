using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.OS.Kernel.Composition.Kernel;

public sealed class KernelInvocationSink(
    IServiceProvider services,
    string caller,
    Func<NeuronId, RuntimeInvocation, Task>? streamAccess = null,
    EdgeAuthority? edge = null) : IInvocationSink
{
    public const string CallerKey = "db.caller";

    private static readonly ConcurrentDictionary<string, Type> Contracts = new(StringComparer.Ordinal);

    public static KernelInvocationSink For(IServiceProvider services, string caller)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(
            services,
            caller,
            edge: services.GetService<EdgeAuthority>());
    }

    internal static void Register(Type contract) => Contracts.TryAdd(NeuronProxy.ContractName(contract), contract);

    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var _ = edge?.EnterInProcess();
        Stamp();
        var invoker = services.GetRequiredService<IOrleansNeuronInvoker>();
        return await invoker.InvokeAsync(target, Stamped(call), cancellationToken).ConfigureAwait(false);
    }

    public async Task Post(NeuronId target, RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var scope = edge?.EnterInProcess();
        Stamp();
        var invoker = services.GetRequiredService<IOrleansNeuronInvoker>();
        _ = await invoker.InvokeAsync(target, Stamped(call), CancellationToken.None).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var _ = edge?.EnterInProcess();
        Stamp();
        if (streamAccess is not null) { await streamAccess(target, call).ConfigureAwait(true); }
        var invoker = services.GetRequiredService<IOrleansNeuronInvoker>();
        if (invoker is IOrleansNeuronStreamInvoker streamInvoker)
        {
            await foreach (var item in streamInvoker.StreamAsync(target, Stamped(call), cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(true))
            {
                yield return item;
            }
            yield break;
        }

        var single = await invoker.InvokeAsync(target, Stamped(call), cancellationToken).ConfigureAwait(true);
        if (single.HasValue)
        {
            yield return single.Value;
        }
    }

    internal static Type? ContractOf(string name)
    {
        if (Contracts.TryGetValue(name, out var known)) { return known; }
        var found = DigitalBrain.Runtime.Http.Surface.LoadedContracts.TryFindInterface(name);
        if (found is not null) { Contracts.TryAdd(name, found); }
        return found;
    }

    internal static string? HostTypeOfLoaded(string type)
    {
        _ = type;
        return "neuron.host";
    }

    private RuntimeInvocation Stamped(RuntimeInvocation call) => string.Equals(call.Behavior, caller, StringComparison.Ordinal) ? call : call with { Behavior = caller };

    private void Stamp() => RequestContext.Set(CallerKey, caller);
}
