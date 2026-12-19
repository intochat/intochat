using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class NeuronProxyCancellationFacts
{
    [Fact]
    public async Task Call_timeout_cancels_the_sink_call_and_throws_timeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new NeuronProxyFacts.Sink
        {
            Answer = async (_, token) => { await AsyncWait.UntilCancelledAsync(token); return null; },
        };
        var probe = NeuronProxy.Create<NeuronProxyFacts.IProbe>(NeuronProxyFacts.Id, sink);

        var started = DateTime.UtcNow;
        await Assert.ThrowsAsync<TimeoutException>(() => probe.Slow(ct));
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromMilliseconds(900), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Caller_cancellation_stays_cancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new NeuronProxyFacts.Sink
        {
            Answer = async (_, token) =>
            {
                entered.TrySetResult();
                await AsyncWait.UntilCancelledAsync(token);
                return null;
            },
        };
        using var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var call = NeuronProxy.Create<NeuronProxyFacts.IProbe>(NeuronProxyFacts.Id, sink).SlowForCancel(source.Token);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public async Task Stream_cancellation_via_WithCancellation_propagates_to_sink_enumerator()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new EnumeratorTokenOnlySink();
        var probe = NeuronProxy.Create<NeuronProxyFacts.IProbe>(NeuronProxyFacts.Id, sink);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in probe.Items(ct).WithCancellation(cts.Token))
            {
                await cts.CancelAsync();
            }
        });

        Assert.True(sink.ObservedCancellation);
    }

    [Fact]
    public void ContractName_on_collectible_interface_does_not_pin_assembly()
    {
        var weak = ReadCollectibleContractName();
        for (var i = 0; i < 10 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReadCollectibleContractName()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CollectibleProxyContract"), AssemblyBuilderAccess.RunAndCollect);
        var module = assembly.DefineDynamicModule("Main");
        var contract = module.DefineType("ICollectibleProbe", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        contract.DefineMethod("Ping", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(Task<int>), Type.EmptyTypes);
        var interfaceType = contract.CreateType();

        Assert.True(interfaceType.IsCollectible);
        Assert.Equal("ICollectibleProbe", NeuronProxy.ContractName(interfaceType));

        return new WeakReference(assembly, trackResurrection: true);
    }

    private sealed class EnumeratorTokenOnlySink : IInvocationSink
    {
        public bool ObservedCancellation { get; private set; }

        public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => Task.FromResult<JsonElement?>(null);

        public Task Post(NeuronId target, RuntimeInvocation call) => Task.CompletedTask;

        public IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => new UnboundEnumerable(this);

        private sealed class UnboundEnumerable(EnumeratorTokenOnlySink owner) : IAsyncEnumerable<JsonElement>
        {
            public IAsyncEnumerator<JsonElement> GetAsyncEnumerator(CancellationToken cancellationToken = default)
                => new UnboundEnumerator(owner, cancellationToken);
        }

        private sealed class UnboundEnumerator(EnumeratorTokenOnlySink owner, CancellationToken cancellationToken) : IAsyncEnumerator<JsonElement>
        {
            private int _step;

            public JsonElement Current => JsonSerializer.SerializeToElement(new NeuronProxyFacts.Item("x", _step), RuntimeProtocol.Json);

            public ValueTask<bool> MoveNextAsync()
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    owner.ObservedCancellation = true;
                    return ValueTask.FromException<bool>(new OperationCanceledException(cancellationToken));
                }

                _step++;
                return ValueTask.FromResult(true);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
