using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;

namespace DigitalBrain.Runtime.Http.Tests.Unit;

public sealed class NeuronSurfaceFacts
{
    [NeuronAlias("test.surface-probe"), DefaultNeuronType("test.surface-probe")]
    public interface ISurfaceProbe
    {
        Task<string> Echo(string text, int count = 1, CancellationToken ct = default);
    }

    private sealed class CapturingDispatcher : IRuntimeInvocationDispatcher
    {
        public string? LastBrainId { get; private set; }
        public RuntimeInvocation? LastInvocation { get; private set; }

        public Task<JsonElement?> DispatchAsync(string brainId, RuntimeInvocation invocation, CancellationToken ct)
        {
            LastBrainId = brainId;
            LastInvocation = invocation;
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement("ok"));
        }
    }

    private sealed class ProbeSink : IInvocationSink
    {
        public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(
                $"{string.Join(",", call.Arguments.Select(static a => a.GetRawText()))}|{call.Method}", RuntimeProtocol.Json));

        public Task Post(NeuronId target, RuntimeInvocation call) => Task.CompletedTask;

        public async IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class ProbeProxy : NeuronProxy, ISurfaceProbe
    {
        public Task<string> Echo(string text, int count = 1, CancellationToken ct = default)
            => CallTask<string>(typeof(ISurfaceProbe).GetMethod(nameof(Echo))!, [text, count, ct]);
    }

    private sealed class ProbeProxies(ISurfaceProbe probe) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => (T)(object)probe;
    }

    private sealed class ProbeNeuron : ISurfaceProbe
    {
        public Task<string> Echo(string text, int count = 1, CancellationToken ct = default)
            => Task.FromResult($"{text}:{count}:{ct.IsCancellationRequested}");
    }

    private sealed class ProbeObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<BrainInstance>();

        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<BrainInstance>();

        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);

        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);

        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);

        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<SignalDelivery>();

        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
            => Task.FromResult<JsonElement?>(null);
    }

    [Fact]
    public async Task Proxy_call_binds_arguments_and_invokes_through_the_one_descriptor_path()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = NeuronProxy.Initialize<ISurfaceProbe>(new ProbeProxy(), NeuronId.Parse("b1/test.surface-probe/1"), new ProbeSink());
        BrainType[] entries =
        [
            new(typeof(ISurfaceProbe).FullName!, "test.surface-probe", TypeKind.Neuron, "test", "", [], []),
        ];
        var surface = new NeuronSurface(
            proxies: new ProbeProxies(probe),
            observer: new ProbeObserver(entries));
        var contract = typeof(ISurfaceProbe).FullName!;

        var named = await surface.Call(contract, "b1/probe/1", nameof(ISurfaceProbe.Echo), """{"text":"hi"}""", ct);
        Assert.Equal("\"hi\",1|Echo", named!.Value.GetString());

        var positional = await surface.Call(contract, "b1/probe/1", nameof(ISurfaceProbe.Echo), """["hello",3]""", ct);
        Assert.Equal("\"hello\",3|Echo", positional!.Value.GetString());
    }

    [Fact]
    public async Task Call_binds_named_object_and_positional_array_arguments()
    {
        var dispatcher = new CapturingDispatcher();
        var surface = new NeuronSurface(dispatcher);
        var contract = typeof(ISurfaceProbe).FullName!;
        var ct = TestContext.Current.CancellationToken;

        var named = await surface.Call("b1", contract, "b1/probe/1", "Echo", """{"text":"hi"}""", ct);
        Assert.Equal("\"ok\"", named!.Value.GetRawText());
        Assert.Equal("b1", dispatcher.LastBrainId);
        Assert.Equal(["\"hi\"", "1"], dispatcher.LastInvocation!.Arguments.Select(static a => a.GetRawText()));

        _ = await surface.Call("b1", contract, "b1/probe/1", "Echo", """["hello",3]""", ct);
        Assert.Equal(["\"hello\"", "3"], dispatcher.LastInvocation!.Arguments.Select(static a => a.GetRawText()));
    }

    [Fact]
    public async Task Call_maps_binding_and_json_errors_to_argument_exception()
    {
        var surface = new NeuronSurface(new CapturingDispatcher());
        var contract = typeof(ISurfaceProbe).FullName!;
        var ct = TestContext.Current.CancellationToken;

        var missing = await Assert.ThrowsAsync<ArgumentException>(() => surface.Call("b1", contract, "b1/probe/1", "Echo", "{}", ct));
        Assert.Contains("missing 'text'", missing.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<ArgumentException>(() => surface.Call("b1", contract, "b1/probe/1", "Echo", "{bad json", ct));
    }
}
