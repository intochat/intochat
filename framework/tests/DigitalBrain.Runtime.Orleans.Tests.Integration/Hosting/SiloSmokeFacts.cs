using System.Collections.Concurrent;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;

public sealed class SiloSmokeFacts(StatefulSilo silo) : IClassFixture<StatefulSilo>
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Silo_HostsAndResolvesCoreServices()
    {
        using var platform = TestStamp.Kernel();
        Assert.NotNull(silo.Services);
        Assert.NotNull(silo.Services.GetService<IGrainFactory>());
        Assert.NotNull(silo.Services.GetService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>());
        Assert.NotNull(silo.Services.GetService<IClusterListeners>());

        var registry = silo.Services.GetRequiredService<NeuronTypeRegistry>();
        Assert.True(registry.TryGet("probe.counter", out var neuronType));
        Assert.Equal(typeof(CounterNeuron), neuronType);

        var counter = silo.Get<ICounter>("smoke/probe.counter/hosting");
        Assert.NotNull(counter);
        Assert.Equal(0, await counter.Value());
    }

    [Fact]
    public async Task Grain_ActivatesOnFirstAddressAndInitializesContext()
    {
        using var platform = TestStamp.Kernel();
        const string brain = "smoke-act";
        var id = NeuronId.Parse($"{brain}/probe.counter/first-address");
        var counter = silo.Get<ICounter>(id.ToString());

        var initialValue = await counter.Value();
        Assert.Equal(0, initialValue);

        var caller = await counter.Caller();
        Assert.NotNull(caller);
    }

    [Fact]
    public async Task TurnDispatch_ExecutesInvocationThroughCatalogAndReturnsOutcome()
    {
        using var platform = TestStamp.Kernel();
        const string brain = "smoke-turn";
        var counter = silo.Get<ICounter>($"{brain}/probe.counter/dispatch");

        var first = await counter.Add(7);
        Assert.Equal(7, first);

        var second = await counter.Add(13);
        Assert.Equal(20, second);
        Assert.Equal(20, await counter.Value());
    }

    [Fact]
    public async Task SignalDelivery_DeliversCommittedSignalToClusterListener()
    {
        using var platform = TestStamp.Kernel();
        const string brain = "smoke-signal";
        var id = NeuronId.Parse($"{brain}/probe.counter/signal-delivery");
        var counter = silo.Get<ICounter>(id.ToString());

        var received = new TaskCompletionSource<(NeuronId Publisher, Noted Signal)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clusterListeners = silo.Services.GetRequiredService<IClusterListeners>();

        await using var subscription = await clusterListeners.Listen<Noted>("smoke-watcher", (pub, sig, token) =>
        {
            if (pub == id)
            {
                received.TrySetResult((pub, sig));
            }
            return Task.CompletedTask;
        });

        await counter.Note("silo-signal-received");

        var (publisher, signal) = await received.Task.WaitAsync(DefaultTimeout, Ct);
        Assert.Equal(id, publisher);
        Assert.Equal("silo-signal-received", signal.Text);
    }

    [Fact]
    public async Task Persistence_StateAndCommittedSignalsSurviveSiloRestart()
    {
        using var platform = TestStamp.Kernel();
        const string brain = "smoke-persist";
        var id = NeuronId.Parse($"{brain}/probe.counter/restart-survival");
        var counter = silo.Get<ICounter>(id.ToString());

        Assert.Equal(42, await counter.Add(42));
        Assert.Equal(42, await counter.Value());

        var historyBefore = await silo.History(brain).Read(id, 0, 10, Ct);
        Assert.Contains(historyBefore.Signals, s => s.Signal is Counted counted && counted.Value == 42);

        await silo.Restart(Ct);

        var counterAfter = silo.Get<ICounter>(id.ToString());
        Assert.Equal(42, await counterAfter.Value());

        Assert.Equal(50, await counterAfter.Add(8));
        Assert.Equal(50, await counterAfter.Value());
    }

    [Fact]
    public async Task Shutdown_SiloTerminatesCleanlyAndReleasesResources()
    {
        using var platform = TestStamp.Kernel();
        string homePath;
        using (var home = new TempHome())
        {
            homePath = home.Path;
            var factory = new LocalSiloHostFactory(new SiloHostRegistration());
            await using (var host = await factory.Start(new InProcessHostOptions { Home = home.Path, Modules = [typeof(HostingModule)] }, Ct))
            {
                var counter = NeuronHosting.Get<ICounter>(host.Services, NeuronId.Parse("smoke-shut/probe.counter/c1"));
                Assert.Equal(10, await counter.Add(10));
            }
        }
        Assert.False(Directory.Exists(homePath));
    }

    private sealed class SiloHostRegistration : IClusterStoreRegistration
    {
        public void Register(ISiloBuilder builder)
        {
            builder.AddBrainStorage(typeof(HostingModule).Assembly);
        }
    }
}
