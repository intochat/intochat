using IntoChat.Capabilities.Connections;
using IntoChat.Invocation;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Sdk.Connectors.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IntoChat.Tests.Unit.Kernel.Capabilities;

public sealed class KernelCapabilityConnectionsFacts
{
    [Fact]
    public async Task Bind_CrossBrain_AwaitsIsBoundAsynchronously_AndRejectsUnbound()
    {
        var ct = TestContext.Current.CancellationToken;
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var services = new ServiceCollection()
            .AddSingleton<IConnectionBindings>(new DeferredBindings(tcs.Task))
            .BuildServiceProvider();

        var sut = new KernelCapabilityConnections(services, services, NullLogger<KernelCapabilityConnections>.Instance);
        var bindTask = sut.Bind<object>(new BrainId("brain-b"), ConnectionKeys.For("brain-a", "demo", "c1"), "app", ct);

        Assert.False(bindTask.IsCompleted);
        tcs.SetResult(false);

        await Assert.ThrowsAsync<ArgumentException>(() => bindTask);
    }

    private sealed class DeferredBindings(Task<bool> resultTask) : IConnectionBindings
    {
        public ValueTask<bool> IsBound(string connectionKey, CancellationToken ct = default) => new(resultTask);
    }
}
