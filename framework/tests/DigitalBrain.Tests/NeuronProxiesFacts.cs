using DigitalBrain.Engine;

namespace DigitalBrain.Tests;

public sealed class NeuronProxiesFacts
{
    private interface IEchoContract
    {
        NeuronId Target { get; }
        ValueTask<string> EchoAsync(string text, CancellationToken ct = default);
    }

    private sealed record EchoRequest(string Text) : Signal;

    private sealed record EchoReply(string Text) : Signal;

    private sealed class EchoProxy(IBrain brain, NeuronId target) : IEchoContract
    {
        public NeuronId Target => target;

        public async ValueTask<string> EchoAsync(string text, CancellationToken ct = default)
        {
            var impulse = await brain.AskAsync<EchoReply>(new EchoRequest(text), ct);
            return impulse.Signal.Text;
        }
    }

    private sealed class EchoNeuron(NeuronId id) : INeuron
    {
        public NeuronId Id => id;

        public ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            for (var i = 0; i < signals.Length; i++)
            {
                if (signals.Span[i] is EchoRequest req)
                {
                    yield return new EchoReply($"echo:{req.Text}");
                }
            }
        }
    }

    [Fact]
    public async Task BrainGetResolvesRegisteredSignalProxyAndRoutesThroughBrain()
    {
        NeuronProxies.Register<IEchoContract>(static (b, id) => new EchoProxy(b, id));

        var ct = TestContext.Current.CancellationToken;
        await using IBrain brain = new Brain(new BrainId("proxy-test"));
        var target = new NeuronId(brain.Id, "echo", "1");
        await brain.MountAsync(new EchoNeuron(target), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<EchoRequest>(new SynapseId("pin:echo"), NeuronTarget.All, target), ct);

        var proxy = brain.Get<IEchoContract>(target);
        Assert.Equal(target, proxy.Target);

        var reply = await proxy.EchoAsync("hello", ct);
        Assert.Equal("echo:hello", reply);
    }
}
