using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit.Hosting;

[NeuronAlias("facts.dispatcher.affine")]
public interface IDispatcherAffineNeuron
{
    Task<string> Mutate(string value);

    [ReadOnlyCall]
    Task<string> Peek();

    Task Notify(string value);
}

[Neuron("facts.dispatcher.affine")]
public sealed class DispatcherAffineNeuron : Neuron, IDispatcherAffineNeuron
{
    public Task<string> Mutate(string value) => Task.FromResult(value);

    [ReadOnlyCall]
    public Task<string> Peek() => Task.FromResult("ok");

    public Task Notify(string value) => Task.CompletedTask;
}

[NeuronAlias("facts.dispatcher.reentrant")]
public interface IDispatcherReentrantNeuron
{
    Task<string> Ping();
}

[Neuron("facts.dispatcher.reentrant")]
[Reentrant]
public sealed class DispatcherReentrantNeuron : Neuron, IDispatcherReentrantNeuron
{
    public Task<string> Ping() => Task.FromResult("pong");
}

[NeuronAlias("facts.dispatcher.stateless")]
public interface IDispatcherStatelessNeuron
{
    Task<string> Compute();
}

[Neuron("facts.dispatcher.stateless")]
[StatelessNeuron]
public sealed class DispatcherStatelessNeuron : Neuron, IDispatcherStatelessNeuron
{
    public Task<string> Compute() => Task.FromResult("42");
}

internal sealed class RecordingCatalog(Func<string, string?> resolve) : INeuronHostCatalog
{
    public int HostTypeCalls { get; private set; }

    public Task<string?> HostType(string neuronType)
    {
        HostTypeCalls++;
        return Task.FromResult(resolve(neuronType));
    }
}

internal sealed class RecordingHost(bool interleavedResult) : INeuronHost
{
    public int IsInterleavedCalls { get; private set; }
    public int InvokeCalls { get; private set; }
    public int InvokeInterleavedCalls { get; private set; }
    public int PostCalls { get; private set; }
    public int PostInterleavedCalls { get; private set; }

    public Task<bool> IsInterleaved(RuntimeInvocation call)
    {
        IsInterleavedCalls++;
        return Task.FromResult(interleavedResult);
    }

    public Task<JsonElement?> Invoke(RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        InvokeCalls++;
        return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement("invoke", RuntimeProtocol.Json));
    }

    public Task<JsonElement?> InvokeInterleaved(RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        InvokeInterleavedCalls++;
        return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement("invoke-interleaved", RuntimeProtocol.Json));
    }

    public Task Post(RuntimeInvocation call)
    {
        PostCalls++;
        return Task.CompletedTask;
    }

    public Task PostInterleaved(RuntimeInvocation call)
    {
        PostInterleavedCalls++;
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<JsonElement> Stream(RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<JsonElement?> InspectState(CancellationToken cancellationToken = default)
        => Task.FromResult<JsonElement?>(null);
}

internal sealed class RecordingGrainFactory(RecordingCatalog catalog, RecordingHost host) : IGrainFactory
{
    public List<GrainId> RequestedHostIds { get; } = [];

    public TGrainInterface GetGrain<TGrainInterface>(string primaryKey, string? grainClassNamePrefix = null)
        where TGrainInterface : IGrainWithStringKey
    {
        if (typeof(TGrainInterface) == typeof(INeuronHostCatalog))
        {
            return (TGrainInterface)(object)catalog;
        }

        throw new NotSupportedException($"Unexpected grain request: {typeof(TGrainInterface).FullName}");
    }

    public TGrainInterface GetGrain<TGrainInterface>(GrainId grainId) where TGrainInterface : IAddressable
    {
        if (typeof(TGrainInterface) == typeof(INeuronHost))
        {
            RequestedHostIds.Add(grainId);
            return (TGrainInterface)(object)host;
        }

        throw new NotSupportedException($"Unexpected grain request: {typeof(TGrainInterface).FullName}");
    }

    public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidKey => throw new NotSupportedException();
    public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerKey => throw new NotSupportedException();
    public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidCompoundKey => throw new NotSupportedException();
    public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerCompoundKey => throw new NotSupportedException();
    public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey) => throw new NotSupportedException();
    public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey) => throw new NotSupportedException();
    public IGrain GetGrain(Type grainInterfaceType, string grainPrimaryKey) => throw new NotSupportedException();
    public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
    public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
    public IAddressable GetGrain(GrainId grainId) => throw new NotSupportedException();
    public IAddressable GetGrain(GrainId grainId, GrainInterfaceType interfaceType) => throw new NotSupportedException();
    public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey) => throw new NotSupportedException();
    public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey, string? grainClassNamePrefix) => throw new NotSupportedException();
    public TGrainObserverInterface CreateObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
    public void DeleteObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
}
