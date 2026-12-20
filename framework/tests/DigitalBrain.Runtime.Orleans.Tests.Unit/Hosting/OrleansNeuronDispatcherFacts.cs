using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit.Hosting;

public sealed class OrleansNeuronDispatcherFacts
{
    [Fact]
    public async Task IndexedAffineNeuronUsesFastPathWithoutCatalogOrIsInterleavedRpcs()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new RecordingCatalog(_ => "neuron.host");
        var host = new RecordingHost(interleavedResult: false);
        var grains = new RecordingGrainFactory(catalog, host);
        var dispatcher = new OrleansNeuronDispatcher(grains, new NeuronTypeRegistry([typeof(DispatcherAffineNeuron)]));

        var target = new NeuronId(new BrainId("alice"), "facts.dispatcher.affine", "item-1");
        var mutateCall = new RuntimeInvocation(string.Empty, "facts.dispatcher.affine", target.ToString(), nameof(IDispatcherAffineNeuron.Mutate), [JsonSerializer.SerializeToElement("x", RuntimeProtocol.Json)]);
        var peekCall = new RuntimeInvocation(string.Empty, "facts.dispatcher.affine", target.ToString(), nameof(IDispatcherAffineNeuron.Peek), []);
        var notifyCall = new RuntimeInvocation(string.Empty, "facts.dispatcher.affine", target.ToString(), nameof(IDispatcherAffineNeuron.Notify), [JsonSerializer.SerializeToElement("y", RuntimeProtocol.Json)]);

        Assert.Equal("invoke", (await dispatcher.InvokeAsync(target, mutateCall, ct))?.GetString());
        Assert.Equal("invoke-interleaved", (await dispatcher.InvokeAsync(target, peekCall, ct))?.GetString());
        await dispatcher.PostAsync(target, notifyCall);

        Assert.Equal((0, 0, 1, 1, 1, 0), (catalog.HostTypeCalls, host.IsInterleavedCalls, host.InvokeCalls, host.InvokeInterleavedCalls, host.PostCalls, host.PostInterleavedCalls));
        Assert.All(grains.RequestedHostIds, id => Assert.Equal("neuron.host", id.Type.ToString()));
    }

    [Fact]
    public async Task IndexedReentrantAndStatelessNeuronsResolveCorrectHostGrainTypesOnFastPath()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new RecordingCatalog(_ => null);
        var host = new RecordingHost(interleavedResult: false);
        var grains = new RecordingGrainFactory(catalog, host);
        var dispatcher = new OrleansNeuronDispatcher(grains, new NeuronTypeRegistry([typeof(DispatcherReentrantNeuron), typeof(DispatcherStatelessNeuron)]));

        var reentrantTarget = new NeuronId(new BrainId("alice"), "facts.dispatcher.reentrant", "r-1");
        var statelessTarget = new NeuronId(new BrainId("alice"), "facts.dispatcher.stateless", "s-1");
        await dispatcher.InvokeAsync(reentrantTarget, new RuntimeInvocation(string.Empty, "facts.dispatcher.reentrant", reentrantTarget.ToString(), nameof(IDispatcherReentrantNeuron.Ping), []), ct);
        await dispatcher.InvokeAsync(statelessTarget, new RuntimeInvocation(string.Empty, "facts.dispatcher.stateless", statelessTarget.ToString(), nameof(IDispatcherStatelessNeuron.Compute), []), ct);

        Assert.Equal(0, catalog.HostTypeCalls);
        Assert.Equal(0, host.IsInterleavedCalls);
        Assert.Equal("neuron.host.reentrant", grains.RequestedHostIds[0].Type.ToString());
        Assert.Equal("neuron.host.stateless", grains.RequestedHostIds[1].Type.ToString());
    }

    [Fact]
    public async Task UnindexedProcessFallsBackToCatalogAndHostIsInterleaved()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new RecordingCatalog(type => type == "remote.reentrant" ? "neuron.host.reentrant" : null);
        var host = new RecordingHost(interleavedResult: true);
        var grains = new RecordingGrainFactory(catalog, host);
        var dispatcher = new OrleansNeuronDispatcher(grains, types: null);

        var target = new NeuronId(new BrainId("alice"), "remote.reentrant", "1");
        var call = new RuntimeInvocation(string.Empty, "remote.reentrant", target.ToString(), "Ping", []);
        var result = await dispatcher.InvokeAsync(target, call, ct);
        await dispatcher.PostAsync(target, call);

        Assert.Equal("invoke-interleaved", result?.GetString());
        Assert.Equal((2, 2, 1, 1), (catalog.HostTypeCalls, host.IsInterleavedCalls, host.InvokeInterleavedCalls, host.PostInterleavedCalls));
        Assert.All(grains.RequestedHostIds, id => Assert.Equal("neuron.host.reentrant", id.Type.ToString()));
    }

    [Fact]
    public async Task UnindexedTypeWithRegistryDefaultsToAffineHostAndFallsBackToHostIsInterleaved()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new RecordingCatalog(_ => "neuron.host.reentrant");
        var host = new RecordingHost(interleavedResult: false);
        var grains = new RecordingGrainFactory(catalog, host);
        var dispatcher = new OrleansNeuronDispatcher(grains, new NeuronTypeRegistry([typeof(DispatcherAffineNeuron)]));

        var target = new NeuronId(new BrainId("alice"), "dynamic.unit.state", "u-1");
        var call = new RuntimeInvocation(string.Empty, "dynamic.unit.state", target.ToString(), "Read", []);
        var result = await dispatcher.InvokeAsync(target, call, ct);

        Assert.Equal("invoke", result?.GetString());
        Assert.Equal((0, 1, 1), (catalog.HostTypeCalls, host.IsInterleavedCalls, host.InvokeCalls));
        Assert.Equal("neuron.host", grains.RequestedHostIds[0].Type.ToString());
    }

    [Fact]
    public async Task RequireHostedThrowsWhenCatalogReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new RecordingCatalog(_ => null);
        var grains = new RecordingGrainFactory(catalog, new RecordingHost(interleavedResult: false));
        var dispatcher = new OrleansNeuronDispatcher(grains, types: null);

        var target = new NeuronId(new BrainId("alice"), "missing.type", "1");
        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.ResolveAsync(target, requireHosted: true, cancellationToken: ct).AsTask());
        Assert.Equal(1, catalog.HostTypeCalls);
    }

    [Fact]
    public async Task UnindexedDeclaredInterleavedCallSkipsHostIsInterleavedRpc()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new RecordingCatalog(_ => "neuron.host");
        var host = new RecordingHost(interleavedResult: false);
        var grains = new RecordingGrainFactory(catalog, host);
        var dispatcher = new OrleansNeuronDispatcher(grains, types: null);

        var target = new NeuronId(new BrainId("alice"), "remote.reader", "1");
        var call = new RuntimeInvocation(string.Empty, "remote.reader", target.ToString(), "Read", [])
        {
            DeclaredInterleaved = true,
        };

        var result = await dispatcher.InvokeAsync(target, call, ct);

        Assert.Equal("invoke-interleaved", result?.GetString());
        Assert.Equal(0, host.IsInterleavedCalls);
        Assert.Equal(1, host.InvokeInterleavedCalls);
    }
}
