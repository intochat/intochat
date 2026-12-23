using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Host.Orleans;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.BrainHost.Kernel;

public sealed class OrleansInvocationSink(
    IOrleansNeuronInvoker invoker,
    string caller,
    Func<NeuronId, RuntimeInvocation, Task>? streamAccess = null,
    CallerAuthority? edge = null) : IInvocationSink
{
    public const string CallerKey = "db.caller";

    private static readonly ConcurrentDictionary<string, Type> Contracts = new(StringComparer.Ordinal);

    public static OrleansInvocationSink For(IServiceProvider services, string caller)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(
            services.GetRequiredService<IOrleansNeuronInvoker>(),
            caller,
            edge: services.GetService<CallerAuthority>());
    }

    internal static void Register(Type contract) => _ = Contracts.TryAdd(NeuronProxy.ContractName(contract), contract);

    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var _ = edge?.EnterInProcess();
        Stamp();
        return await invoker.InvokeAsync(target, Stamped(call), cancellationToken).ConfigureAwait(false);
    }

    public async Task Post(NeuronId target, RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var scope = edge?.EnterInProcess();
        Stamp();
        _ = await invoker.InvokeAsync(target, Stamped(call), CancellationToken.None).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var _ = edge?.EnterInProcess();
        Stamp();
        if (streamAccess is not null) { await streamAccess(target, call).ConfigureAwait(true); }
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
        var found = IntoChat.Host.Http.Surface.LoadedContracts.TryFindInterface(name);
        if (found is not null) { _ = Contracts.TryAdd(name, found); }
        return found;
    }

    private RuntimeInvocation Stamped(RuntimeInvocation call) => string.Equals(call.Behavior, caller, StringComparison.Ordinal) ? call : call with { Behavior = caller };

    private void Stamp() => RequestContext.Set(CallerKey, caller);
}
