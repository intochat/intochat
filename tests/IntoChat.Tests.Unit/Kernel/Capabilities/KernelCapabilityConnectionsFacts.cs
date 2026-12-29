using IntoChat.Capabilities.Connections;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Neurons;
using IntoChat.Sdk.Connectors.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Kernel.Tests.Unit.Capabilities;

public sealed class KernelCapabilityConnectionsFacts
{
    private const string ConnectorId = "demo";
    private static readonly BrainId CallerBrain = new("alice");
    private static readonly BrainId OwnerBrain = new("bob");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BindDoesNotBlockCallingThreadWhenBindingCheckIsPending()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bindings = new DelegateConnectionBindings((_, _) => new ValueTask<bool>(gate.Task));
        var expected = new FakeCapability();
        var connections = CreateConnections(expected, bindings);
        var key = ConnectionKeys.For(OwnerBrain.Value, ConnectorId, "c1");

        var bindTask = connections.Bind<ITestCapability>(CallerBrain, key, "files", Ct);

        Assert.False(bindTask.IsCompleted);

        gate.SetResult(true);
        var bound = await bindTask;
        Assert.Same(expected, bound);
    }

    [Fact]
    public async Task BindSucceedsForAuthorizedCrossBrainConnection()
    {
        string? checkedKey = null;
        var bindings = new DelegateConnectionBindings((key, _) =>
        {
            checkedKey = key;
            return ValueTask.FromResult(true);
        });
        var expected = new FakeCapability();
        var connections = CreateConnections(expected, bindings);
        var key = ConnectionKeys.For(OwnerBrain.Value, ConnectorId, "c2");

        var bound = await connections.Bind<ITestCapability>(CallerBrain, key, "files", Ct);

        Assert.Same(expected, bound);
        Assert.Equal(key, checkedKey);
    }

    [Fact]
    public async Task BindRejectsUnauthorizedCrossBrainConnection()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bindings = new DelegateConnectionBindings((_, _) => new ValueTask<bool>(gate.Task));
        var connections = CreateConnections(new FakeCapability(), bindings);
        var key = ConnectionKeys.For(OwnerBrain.Value, ConnectorId, "c3");

        var bindTask = connections.Bind<ITestCapability>(CallerBrain, key, "files", Ct);
        Assert.False(bindTask.IsCompleted);

        gate.SetResult(false);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => bindTask);

        Assert.Equal("key", error.ParamName);
        Assert.Contains("The connection belongs to another brain.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BindRejectsCrossBrainConnectionWhenBindingsServiceIsMissing()
    {
        var connections = CreateConnections(new FakeCapability(), bindings: null);
        var key = ConnectionKeys.For(OwnerBrain.Value, ConnectorId, "c4");

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            connections.Bind<ITestCapability>(CallerBrain, key, "files", Ct));

        Assert.Equal("key", error.ParamName);
        Assert.Contains("The connection belongs to another brain.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BindBypassesConnectionBindingsForSameBrainOwner()
    {
        var calls = 0;
        var bindings = new DelegateConnectionBindings((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return ValueTask.FromResult(false);
        });
        var expected = new FakeCapability();
        var connections = CreateConnections(expected, bindings);
        var key = ConnectionKeys.For(CallerBrain.Value, ConnectorId, "c5");

        var bound = await connections.Bind<ITestCapability>(CallerBrain, key, "files", Ct);

        Assert.Same(expected, bound);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task BindPropagatesCancellationFromConnectionBindings()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bindings = new DelegateConnectionBindings((_, token) => WaitUntilCanceledAsync(started, token));
        var connections = CreateConnections(new FakeCapability(), bindings);
        var key = ConnectionKeys.For(OwnerBrain.Value, ConnectorId, "c6");

        var bindTask = connections.Bind<ITestCapability>(CallerBrain, key, "files", cts.Token);
        await started.Task.WaitAsync(Ct);
        Assert.False(bindTask.IsCompleted);

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bindTask);
    }

    [Fact]
    public async Task ConcurrentCrossBrainBindsProceedConcurrentlyWithoutBlockingThreads()
    {
        const int concurrency = 32;
        var entered = 0;
        var allEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bindings = new DelegateConnectionBindings((_, _) =>
        {
            if (Interlocked.Increment(ref entered) == concurrency)
            {
                allEntered.TrySetResult();
            }

            return new ValueTask<bool>(release.Task);
        });
        var expected = new FakeCapability();
        var connections = CreateConnections(expected, bindings);
        var key = ConnectionKeys.For(OwnerBrain.Value, ConnectorId, "c7");

        var tasks = new Task<ITestCapability>[concurrency];
        for (var i = 0; i < concurrency; i++)
        {
            tasks[i] = connections.Bind<ITestCapability>(CallerBrain, key, "files", Ct);
        }

        await allEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.All(tasks, task => Assert.False(task.IsCompleted));

        release.SetResult(true);
        var results = await Task.WhenAll(tasks);

        Assert.All(results, bound => Assert.Same(expected, bound));
    }

    private static async ValueTask<bool> WaitUntilCanceledAsync(TaskCompletionSource started, CancellationToken ct)
    {
        started.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        return true;
    }

    private static KernelCapabilityConnections CreateConnections(ITestCapability capability, IConnectionBindings? bindings)
    {
        var plainServices = new ServiceCollection()
            .AddSingleton<INeuronProxies>(new FakeNeuronProxies(capability))
            .BuildServiceProvider();

        var serviceCollection = new ServiceCollection()
            .AddSingleton<IReadOnlyList<ConnectorDefinition>>([new ConnectorDefinition(ConnectorId, "Demo", [], [])]);

        if (bindings is not null)
        {
            serviceCollection.AddSingleton(bindings);
        }

        var services = serviceCollection.BuildServiceProvider();
        return new KernelCapabilityConnections(plainServices, services, NullLogger<KernelCapabilityConnections>.Instance);
    }

    private interface ITestCapability;

    private sealed class FakeCapability : ITestCapability;

    private sealed class FakeNeuronProxies(ITestCapability capability) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => (T)(object)capability;
    }

    private sealed class DelegateConnectionBindings(Func<string, CancellationToken, ValueTask<bool>> handler) : IConnectionBindings
    {
        public ValueTask<bool> IsBound(string connectionKey, CancellationToken cancellationToken = default)
            => handler(connectionKey, cancellationToken);
    }
}
