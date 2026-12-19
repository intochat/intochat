using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Kernel.Testing;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Brains;

namespace IntoChat.OS.Kernel.Composition.Kernel;

public sealed class OsKernel(IGrainFactory grains, IBrainMembership? membership = null, IServiceProvider? services = null) : IKernel
{
    public static OsKernel For(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IGrainFactory>(services),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<IBrainMembership>(services),
            services);
    }

    public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken = default) where T : class
        => Instances(TypeOf(typeof(T)), cancellationToken);

    public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
        => InstancesIn(BrainScope.CurrentId(), type, cancellationToken);

    public async IAsyncEnumerable<BrainInstance> InstancesIn(string brain, string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        string[] types = type is null ? await grains.GetGrain<IInstanceTypes>(brain).List().WaitAsync(cancellationToken) : [type];
        foreach (var each in types)
        {
            foreach (var instance in await grains.GetGrain<IInstanceDirectory>(InstanceDirectoryKey.Of(brain, each)).List().WaitAsync(cancellationToken))
            { yield return instance; }
        }
    }

    private DigitalBrain.Access.ICallerAmbient? Callers => services?.GetService(typeof(DigitalBrain.Access.ICallerAmbient)) as DigitalBrain.Access.ICallerAmbient;

    public async Task<BrainType[]> Types(CancellationToken cancellationToken = default)
    {
        if (Callers?.Current is not null)
        {
            return await grains.GetGrain<ITypeTable>(BrainScope.CurrentId()).List().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        using var asKernel = (services?.GetService(typeof(DigitalBrain.Access.EdgeAuthority)) as DigitalBrain.Access.EdgeAuthority)?.EnterKernel(BrainId.Kernel);
        return await grains.GetGrain<ICompiledTypeTable>(TypeTableKey.NoBrain).List().WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string[]> Brains(CancellationToken cancellationToken = default)
    {
        var current = BrainScope.CurrentId();
        var person = Callers?.Current?.For ?? throw new UnauthorizedAccessException("Listing brains requires a caller acting for a person.");
        var source = membership ?? throw new InvalidOperationException("No brain membership source registered: register IBrainMembership (AddIntoChatOSConnections) before listing brains.");
        var members = await source.BrainsOf(person.Principal, cancellationToken).WaitAsync(cancellationToken);
        return members.Contains(current, StringComparer.Ordinal) ? members : [current, .. members];
    }

    public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default)
        => SynapseObservation.List(services, BrainScope.CurrentId(), cancellationToken);

    public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default)
        => SynapseObservation.Deliveries(services, BrainScope.CurrentId(), cancellationToken);

    public Task<BrainInstance[]> Running(CancellationToken cancellationToken = default)
        => Task.FromResult(Array.Empty<BrainInstance>());

    public Task Retire(string type, string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var brain = BrainScope.CurrentId();
        if (!BrainKey.BelongsTo(key, brain)) { throw new UnauthorizedAccessException($"'{key}' is not in the caller's brain."); }
        return grains.GetGrain<IInstanceDirectory>(InstanceDirectoryKey.Of(brain, type)).Retire(key).WaitAsync(cancellationToken);
    }

    public async Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
    {
        var hostType = KernelInvocationSink.HostTypeOfLoaded(id.Type) ?? KernelTestHooks.BrainAffineHost;
        var host = grains.GetGrain<DigitalBrain.Runtime.Orleans.Hosting.INeuronHost>(Orleans.Runtime.GrainId.Create(hostType, id.ToString()));
        return await host.InspectState(cancellationToken).ConfigureAwait(false);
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
        var edge = services?.GetService(typeof(DigitalBrain.Access.EdgeAuthority)) as DigitalBrain.Access.EdgeAuthority;
        using var _ = edge?.EnterKernel(brain);
        if (operationId is { Length: > 0 } id && services is not null)
        {
            var operationsQuery = services.GetService(typeof(DigitalBrain.Operations.IOperationsQuery)) as DigitalBrain.Operations.IOperationsQuery;
            var operations = services.GetService(typeof(DigitalBrain.Operations.IOperations)) as DigitalBrain.Operations.IOperations;
            var operation = new DigitalBrain.Operations.OperationId(id);
            if (operationsQuery is not null && operations is not null
                && await operationsQuery.Read(operation, cancellationToken).ConfigureAwait(false) is { Result: null })
            {
                await operations.Cancel(operation, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private ITypeTable TypeTable(string brain)
    {
        if (!BrainScope.IsValidId(brain)) { throw new ArgumentException($"'{brain}' is not a brain id.", nameof(brain)); }
        return grains.GetGrain<ITypeTable>(brain);
    }

    public string TypeOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (DigitalBrain.Contracts.PlainNeuronContracts.TypeOf(contract) is { } plain) { return plain; }
        try { return grains.GetGrain(contract, "_").GetGrainId().Type.ToString()!; }
        catch (ArgumentException error) { throw new ArgumentException($"{contract.Name} has no single grain type: {error.Message}", nameof(contract), error); }
    }

    internal static string? StillGrainType(IGrainFactory grains, Type contract)
    {
        try { return grains.GetGrain(contract, "_").GetGrainId().Type.ToString(); }
        catch (ArgumentException) { return null; }
    }
}
