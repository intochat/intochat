using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Access;
using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace DigitalBrain.Runtime.Orleans;

internal sealed class ClusterBrainObserver(IGrainFactory grains, IServiceProvider services) : IBrainObserver
{
    public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken = default) where T : class
        => Instances(TypeOf(typeof(T)), cancellationToken);

    public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
        => InstancesIn(StampedBrainId(), type, cancellationToken);

    public async IAsyncEnumerable<BrainInstance> InstancesIn(string brain, string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        string[] types = type is null
            ? await grains.GetGrain<IInstanceTypes>(brain).List().WaitAsync(cancellationToken).ConfigureAwait(false)
            : [type];
        foreach (var each in types)
        {
            foreach (var instance in await grains.GetGrain<IInstanceDirectory>(InstanceDirectoryKey.Of(brain, each)).List().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return instance;
            }
        }
    }

    public Task<BrainType[]> Types(CancellationToken cancellationToken = default)
        => grains.GetGrain<ICompiledTypeTable>(TypeTableKey.NoBrain).List().WaitAsync(cancellationToken);

    public Task<string[]> Brains(CancellationToken cancellationToken = default)
        => Task.FromResult<string[]>([StampedBrainId()]);

    public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default)
        => services.GetService<Storage.OrleansBrainCoordinator>() is { } coordinator
            ? SynapseObservation.List(coordinator, StampedBrainId(), cancellationToken)
            : Task.FromResult<ObservedWire[]>([]);

    public async Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
    {
        var grainType = services.GetService<Hosting.NeuronTypeRegistry>() is { } types && types.TryGetRegistration(id.Type, out var registration)
            ? Hosting.NeuronTypeRegistry.GrainTypeOf(registration.Policy)
            : Hosting.NeuronTypeRegistry.AffineGrainType;
        var host = grains.GetGrain<Hosting.INeuronHost>(global::Orleans.Runtime.GrainId.Create(grainType, id.ToString()));
        return await host.InspectState(cancellationToken).ConfigureAwait(false);
    }

    public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default)
        => services.GetService<DeliveryHub>() is { } hub
            ? hub.Listen(StampedBrainId(), cancellationToken)
            : EmptyDeliveries(cancellationToken);

    private static async IAsyncEnumerable<SignalDelivery> EmptyDeliveries([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.CompletedTask;
        yield break;
    }

    private static string StampedBrainId()
        => OrleansCallerAmbient.Instance.Current?.Brain.Value
            ?? throw new InvalidOperationException("No caller is stamped on this runtime observer call.");

    private string TypeOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type is { } plain) { return plain; }
        try { return grains.GetGrain(contract, "_").GetGrainId().Type.ToString()!; }
        catch (ArgumentException error)
        {
            throw new ArgumentException($"{contract.Name} has no single grain type: {error.Message}", nameof(contract), error);
        }
    }
}

[Alias("kernel.instance-directory")]
public interface IInstanceDirectory : IGrainWithStringKey
{
    Task Register(string key, string? creator);
    Task Retire(string key);
    Task<BrainInstance[]> List();
}

[Alias("kernel.instance-types")]
public interface IInstanceTypes : IGrainWithStringKey
{
    Task Add(string type);
    Task<string[]> List();
}

public static class InstanceDirectoryKey
{
    public static string Of(string brain, string type) => brain + "/" + type;
}

public static class TypeTableKey
{
    public const string NoBrain = "/";
}

[Alias("kernel.compiled-type-table")]
public interface ICompiledTypeTable : IGrainWithStringKey
{
    Task<BrainType[]> List();
    Task<string?> HostType(string type);
}
