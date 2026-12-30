using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Kernel;
using IntoChat.Sdk.Storage.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Software.Orleans.Kernel;

internal sealed class OsKernel(
    IGrainFactory grains,
    IBrainMembership? membership = null,
    ICallerAmbient? callers = null,
    CallerAuthority? edge = null,
    IOperationsQuery? operationsQuery = null,
    IOperations? operations = null,
    IContractAssemblySource? contractAssemblies = null) : IKernel
{
    private readonly Lazy<HashSet<string>> _restrictedTypes = new(() => CollectRestrictedNeuronTypes(contractAssemblies));

    public static OsKernel For(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(
            services.GetRequiredService<IGrainFactory>(),
            services.GetService<IBrainMembership>(),
            services.GetService<ICallerAmbient>(),
            services.GetService<CallerAuthority>(),
            services.GetService<IOperationsQuery>(),
            services.GetService<IOperations>(),
            services.GetService<IContractAssemblySource>());
    }

    public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken = default) where T : class
        => Instances(TypeOf(typeof(T)), cancellationToken);

    public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
        => InstancesIn(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), type, cancellationToken);

    internal const int MaxDirectoryReadConcurrency = 12;

    public async IAsyncEnumerable<BrainInstance> InstancesIn(string brain, string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        RequireCallerBrainIfPresent(brain);
        if (type is not null)
        {
            foreach (var instance in await grains.GetGrain<IInstanceDirectory>($"{brain}/{type}").List().WaitAsync(cancellationToken))
            {
                yield return instance;
            }

            yield break;
        }

        var types = await grains.GetGrain<IInstanceTypes>(brain).List().WaitAsync(cancellationToken);
        if (types.Length == 0)
        {
            yield break;
        }

        if (types.Length == 1)
        {
            foreach (var instance in await grains.GetGrain<IInstanceDirectory>($"{brain}/{types[0]}").List().WaitAsync(cancellationToken))
            {
                yield return instance;
            }

            yield break;
        }

        var batches = new BrainInstance[types.Length][];
        using var gate = new SemaphoreSlim(MaxDirectoryReadConcurrency, MaxDirectoryReadConcurrency);
        var tasks = new Task[types.Length];
        for (var i = 0; i < types.Length; i++)
        {
            var index = i;
            var eachType = types[index];
            tasks[index] = FetchDirectoryBatchAsync(gate, brain, eachType, batches, index, cancellationToken);
        }

        await Task.WhenAll(tasks);
        foreach (var batch in batches)
        {
            foreach (var instance in batch)
            {
                yield return instance;
            }
        }
    }

    private async Task FetchDirectoryBatchAsync(
        SemaphoreSlim gate,
        string brain,
        string eachType,
        BrainInstance[][] batches,
        int index,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            batches[index] = await grains.GetGrain<IInstanceDirectory>($"{brain}/{eachType}").List().WaitAsync(ct);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<BrainType[]> Types(CancellationToken cancellationToken = default)
    {
        if (callers?.Current is not null)
        {
            return await grains.GetGrain<ITypeTable>(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId()).List().WaitAsync(cancellationToken);
        }

        using var asKernel = edge?.EnterKernel(BrainId.Kernel);
        return await grains.GetGrain<ICompiledTypeTable>("_").List().WaitAsync(cancellationToken);
    }

    public async Task<string[]> Brains(CancellationToken cancellationToken = default)
    {
        var current = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId();
        var person = callers?.Current?.For ?? throw new UnauthorizedAccessException("Listing brains requires a caller acting for a person.");
        if (membership is null)
        {
            return [current];
        }

        var members = await membership.BrainsOf(person.Principal, cancellationToken).WaitAsync(cancellationToken);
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
        var brain = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId();
        if (!BrainExtensions.BelongsTo(key, brain)) { throw new UnauthorizedAccessException($"'{key}' is not in the caller's brain."); }
        return grains.GetGrain<IInstanceDirectory>($"{brain}/{type}").Retire(key).WaitAsync(cancellationToken);
    }

    public async Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
    {
        var caller = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.Instance.Current
            ?? callers?.Current
            ?? throw new UnauthorizedAccessException("Reading neuron state requires an authenticated caller.");
        if (caller.Actor is not Actor.Kernel)
        {
            if (caller.IsApp || caller.Actor is Actor.Agent)
            {
                throw new UnauthorizedAccessException($"Reading state of '{id}' requires a direct person or kernel caller.");
            }

            if (!string.Equals(caller.Brain.Value, id.Brain.Value, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"'{id}' is not in the caller's brain.");
            }

            if (_restrictedTypes.Value.Contains(id.Type))
            {
                throw new UnauthorizedAccessException($"Reading state of internal or secret neuron '{id}' is not permitted.");
            }
        }
        await Task.CompletedTask;
        return null;
    }

    public Task<Feature[]> Features(string brain, CancellationToken cancellationToken = default)
    {
        RequireCallerBrainIfPresent(brain);
        return TypeTable(brain).Features().WaitAsync(cancellationToken);
    }

    public Task LoadFeature(string brain, Feature feature, BrainType[] types, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(types);
        RequireCallerBrainIfPresent(brain, rejectApps: true);
        return TypeTable(brain).Load(feature, types).WaitAsync(cancellationToken);
    }

    public Task UnloadFeature(string brain, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        RequireCallerBrainIfPresent(brain, rejectApps: true);
        return TypeTable(brain).Unload(name).WaitAsync(cancellationToken);
    }

    private void RequireCallerBrainIfPresent(string brain, bool rejectApps = false)
    {
        var caller = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.Instance.Current ?? callers?.Current;
        if (caller is null || caller.Actor is Actor.Kernel)
        {
            return;
        }

        if (rejectApps && caller.IsApp)
        {
            throw new UnauthorizedAccessException($"App caller cannot manage features of '{brain}'.");
        }

        if (!string.Equals(caller.Brain.Value, brain, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"'{brain}' is not the caller's brain.");
        }
    }

    private static HashSet<string> CollectRestrictedNeuronTypes(IContractAssemblySource? source)
    {
        var restricted = new HashSet<string>(StringComparer.Ordinal) { "identity.vault" };
        IEnumerable<Assembly> assemblies = source is not null
            ? [typeof(ISoftware).Assembly, typeof(IBrainLifecycle).Assembly, typeof(OsKernel).Assembly, .. source.ContractAssemblies()]
            : [typeof(ISoftware).Assembly, typeof(IBrainLifecycle).Assembly, typeof(OsKernel).Assembly];
        foreach (var assembly in assemblies.Distinct())
        {
            foreach (var preserved in IntoChat.Contracts.AssemblyTypeRegistry.GetTypes(assembly))
            {
                var type = preserved.Type;
                if (!type.IsDefined(typeof(InternalAttribute), inherit: false)
                    && !type.IsDefined(typeof(SecretAttribute), inherit: false))
                {
                    continue;
                }

                if (type.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type is { Length: > 0 } dnt)
                {
                    restricted.Add(dnt);
                }

                if (type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias is { Length: > 0 } alias)
                {
                    restricted.Add(alias);
                }

                if (type.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type is { Length: > 0 } neuron)
                {
                    restricted.Add(neuron);
                }
            }
        }

        return restricted;
    }

    public async Task CancelFlow(BrainId brain, NeuronId flowId, string? operationId, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        using var _ = edge?.EnterKernel(brain);
        if (operationId is { Length: > 0 } id && operationsQuery is not null && operations is not null)
        {
            var operation = new OperationId(id);
            if (await operationsQuery.Read(operation, cancellationToken) is { Result: null })
            {
                await operations.Cancel(operation, cancellationToken);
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
