using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Host.Brains;
using IntoChat.Host.Kernel;
using IntoChat.Kernel;
using IntoChat.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.BrainHost.Kernel;

public sealed class OsKernel(
    IGrainFactory grains,
    IBrainMembership? membership = null,
    ICallerAmbient? callers = null,
    CallerAuthority? edge = null,
    IOperationsQuery? operationsQuery = null,
    IOperations? operations = null) : IKernel
{
    public static OsKernel For(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(
            services.GetRequiredService<IGrainFactory>(),
            services.GetService<IBrainMembership>(),
            services.GetService<ICallerAmbient>(),
            services.GetService<CallerAuthority>(),
            services.GetService<IOperationsQuery>(),
            services.GetService<IOperations>());
    }

    public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken = default) where T : class
        => Instances(TypeOf(typeof(T)), cancellationToken);

    public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
        => InstancesIn(IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId(), type, cancellationToken);

    public async IAsyncEnumerable<BrainInstance> InstancesIn(string brain, string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        string[] types = type is null ? await grains.GetGrain<IInstanceTypes>(brain).List().WaitAsync(cancellationToken) : [type];
        foreach (var each in types)
        {
            foreach (var instance in await grains.GetGrain<IInstanceDirectory>($"{brain}/{each}").List().WaitAsync(cancellationToken))
            { yield return instance; }
        }
    }

    public async Task<BrainType[]> Types(CancellationToken cancellationToken = default)
    {
        if (callers?.Current is not null)
        {
            return await grains.GetGrain<ITypeTable>(IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId()).List().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        using var asKernel = edge?.EnterKernel(BrainId.Kernel);
        return await grains.GetGrain<ICompiledTypeTable>("_").List().WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string[]> Brains(CancellationToken cancellationToken = default)
    {
        var current = IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId();
        var person = callers?.Current?.For ?? throw new UnauthorizedAccessException("Listing brains requires a caller acting for a person.");
        var source = membership ?? throw new InvalidOperationException("No brain membership source registered.");
        var members = await source.BrainsOf(person.Principal, cancellationToken).WaitAsync(cancellationToken);
        return members.Contains(current, StringComparer.Ordinal) ? members : [current, .. members];
    }

    public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default)
        => Task.FromResult(Array.Empty<ObservedWire>());

    public async IAsyncEnumerable<SignalDelivery> Deliveries([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<BrainInstance[]> Running(CancellationToken cancellationToken = default)
        => Task.FromResult(Array.Empty<BrainInstance>());

    public Task Retire(string type, string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var brain = IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId();
        if (!BrainExtensions.BelongsTo(key, brain)) { throw new UnauthorizedAccessException($"'{key}' is not in the caller's brain."); }
        return grains.GetGrain<IInstanceDirectory>($"{brain}/{type}").Retire(key).WaitAsync(cancellationToken);
    }

    public async Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
    {
        var stateGrain = grains.GetGrain<IntoChat.Host.Persistence.INeuronPersistentStateGrain>(id.ToString());
        var envelope = await stateGrain.ReadAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        return envelope?.JsonPayload is { Length: > 0 } json ? System.Text.Json.JsonElement.Parse(json) : null;
    }

    public Task<Feature[]> Features(string brain, CancellationToken cancellationToken = default)
        => TypeTable(brain).Features().WaitAsync(cancellationToken);

    public Task LoadFeature(string brain, Feature feature, BrainType[] types, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(types);
        return TypeTable(brain).Load(feature, types).WaitAsync(cancellationToken);
    }

    public Task UnloadFeature(string brain, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return TypeTable(brain).Unload(name).WaitAsync(cancellationToken);
    }

    public async Task CancelFlow(BrainId brain, NeuronId flowId, string? operationId, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        using var _ = edge?.EnterKernel(brain);
        if (operationId is { Length: > 0 } id && operationsQuery is not null && operations is not null)
        {
            var operation = new OperationId(id);
            if (await operationsQuery.Read(operation, cancellationToken).ConfigureAwait(false) is { Result: null })
            {
                await operations.Cancel(operation, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private ITypeTable TypeTable(string brain)
    {
        if (!BrainId.IsValid(brain)) { throw new ArgumentException($"'{brain}' is not a brain id.", nameof(brain)); }
        return grains.GetGrain<ITypeTable>(brain);
    }

    public string TypeOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (IntoChat.Contracts.PlainNeuronContracts.TypeOf(contract) is { } plain) { return plain; }
        try { return grains.GetGrain(contract, "_").GetGrainId().Type.ToString()!; }
        catch (ArgumentException error) { throw new ArgumentException($"{contract.Name} has no single grain type: {error.Message}", nameof(contract), error); }
    }

    internal static string? StillGrainType(IGrainFactory grains, Type contract)
    {
        try { return grains.GetGrain(contract, "_").GetGrainId().Type.ToString(); }
        catch (ArgumentException) { return null; }
    }
}
