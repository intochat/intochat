using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Tools;
using Xunit;

namespace IntoChat.Tests.Unit.Modules.Tools;

public sealed class ToolCapabilitySourceConcurrencyFacts
{
    [Fact]
    public async Task Read_RejectsCrossBrainBeforeDispatchingAnyRpcs()
    {
        var ct = TestContext.Current.CancellationToken;
        var observer = new CountingObserver();
        var source = new ToolCapabilitySource(observer, plain: null, resolveSource: null);

        using (OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("brain-a"), "p1")))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.Read("brain-b", ct));
        }

        Assert.Equal(0, observer.TypesCalls);
    }

    private sealed class CountingObserver : IBrainObserver
    {
        public int TypesCalls { get; private set; }
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) { TypesCalls++; return Task.FromResult(Array.Empty<BrainType>()); }
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<string>());
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken = default) where T : class => Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => Empty<BrainInstance>();
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<ObservedWire>());
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => Empty<SignalDelivery>();
        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<System.Text.Json.JsonElement?>(null);
        private static async IAsyncEnumerable<T> Empty<T>() { await Task.CompletedTask; yield break; }
    }
}
