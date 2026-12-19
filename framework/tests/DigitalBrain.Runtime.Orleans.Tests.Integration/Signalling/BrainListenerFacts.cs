using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Signalling;

internal static class Listening
{
    public static IBrainListeners Listeners(this SynapseSilo silo) => silo.Services.GetRequiredService<IBrainListeners>();

    public static Task<IAsyncDisposable> Record(this IBrainListeners listeners, string brain, ConcurrentQueue<string> into)
        => listeners.Listen<Counted>(new BrainId(brain), (signal, _) =>
        {
            into.Enqueue("counted:" + signal.Value);
            return Task.CompletedTask;
        });

    public static Task Until(ConcurrentQueue<string> queue, int count, CancellationToken ct)
        => AsyncWait.EventuallyAsync(() => queue.Count >= count, TimeSpan.FromSeconds(20), ct: ct);
}

public sealed class BrainListenerFacts(SessionSilo silo) : IClassFixture<SessionSilo>
{
    [Fact]
    public async Task Listen_ensures_the_listener_neuron_and_every_signal_of_the_brain_reaches_the_handler_once_in_brain_order()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        await silo.Get<ICounter>("bl-order/probe.counter/early").Add(100);
        var heard = new ConcurrentQueue<string>();
        await using var registration = await silo.Listeners().Record("bl-order", heard);
        Assert.Equal(1, await silo.Subscriptions("bl-order/runtime.listener/bl-order", "probe.counted"));

        var a = silo.Get<ICounter>("bl-order/probe.counter/a");
        var b = silo.Get<ICounter>("bl-order/probe.counter/b");
        await a.Add(1);
        await b.Add(10);
        await a.Add(1);
        await b.Add(10);
        await Listening.Until(heard, 4, ct);
        await ProbeLog.WaitWindowAsync(TimeSpan.FromMilliseconds(500), ct);
        Assert.Equal(["counted:1", "counted:10", "counted:2", "counted:20"], heard);
    }

    [Fact]
    public async Task Disposing_a_registration_stops_delivery_to_that_handler_only()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var first = new ConcurrentQueue<string>();
        var second = new ConcurrentQueue<string>();
        var one = await silo.Listeners().Record("bl-dispose", first);
        await using var two = await silo.Listeners().Record("bl-dispose", second);
        var counter = silo.Get<ICounter>("bl-dispose/probe.counter/c");
        await counter.Add(1);
        await Listening.Until(second, 1, ct);
        await Listening.Until(first, 1, ct);

        await one.DisposeAsync();
        await counter.Add(1);
        await Listening.Until(second, 2, ct);
        await ProbeLog.WaitWindowAsync(TimeSpan.FromMilliseconds(300), ct);
        Assert.Equal(["counted:1"], first);
        Assert.Equal(["counted:1", "counted:2"], second);
    }

    [Fact]
    public async Task A_listener_of_brain_A_never_receives_brain_B_and_a_throwing_handler_does_not_stop_the_others()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var listeners = silo.Listeners();
        var failures = ((BrainListeners)listeners).Failures;
        await using var boom = await listeners.Listen<Counted>(new BrainId("bl-a"), (_, _) => throw new InvalidOperationException("boom"));
        var heard = new ConcurrentQueue<string>();
        await using var good = await listeners.Record("bl-a", heard);

        await silo.Get<ICounter>("bl-b/probe.counter/other").Add(5);
        await silo.Get<ICounter>("bl-a/probe.counter/mine").Add(7);
        await Listening.Until(heard, 1, ct);
        await ProbeLog.WaitWindowAsync(TimeSpan.FromMilliseconds(500), ct);
        Assert.Equal(["counted:7"], heard);
        Assert.True(((BrainListeners)listeners).Failures > failures);
    }

    [Fact]
    public async Task The_listener_runs_on_the_silo_that_hosts_the_brain_and_delivers_to_handlers_registered_there()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var heard = new ConcurrentQueue<string>();
        await using var registration = await silo.Listeners().Record("bl-local", heard);
        var local = silo.Services.GetRequiredService<ILocalSiloDetails>().SiloAddress.ToString();
        Assert.Equal(local, await NeuronHosting.Get<IBrainListenerHost>(silo.Services, NeuronId.Parse("bl-local/runtime.listener/bl-local")).Silo());
        await silo.Get<ICounter>("bl-local/probe.counter/c").Add(3);
        await Listening.Until(heard, 1, ct);
        Assert.Equal(["counted:3"], heard);
    }
}

public sealed class BrainListenerRestartFacts(SessionSilo silo) : IClassFixture<SessionSilo>
{
    [Fact]
    public async Task After_a_silo_restart_the_listener_resumes_from_its_brain_cursor_without_duplicates()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var before = new ConcurrentQueue<string>();
        await using (await silo.Listeners().Record("bl-restart", before))
        {
            await silo.Get<ICounter>("bl-restart/probe.counter/c").Add(1);
            await Listening.Until(before, 1, ct);
        }
        Assert.Equal(["counted:1"], before);

        await silo.Restart(ct);
        var after = new ConcurrentQueue<string>();
        await using var registration = await silo.Listeners().Record("bl-restart", after);
        Assert.Equal(1, await silo.Subscriptions("bl-restart/runtime.listener/bl-restart", "probe.counted"));
        await silo.Get<ICounter>("bl-restart/probe.counter/c").Add(1);
        await Listening.Until(after, 1, ct);
        await ProbeLog.WaitWindowAsync(TimeSpan.FromMilliseconds(500), ct);
        Assert.Equal(["counted:2"], after);
    }
}

public sealed class BrainListenerTtlFacts(SessionTtlSilo silo) : IClassFixture<SessionTtlSilo>
{
    [Fact]
    public async Task With_no_handler_for_a_full_SessionTtl_the_listener_removes_its_synapse()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string Listener = "bl-sweep/runtime.listener/bl-sweep";
        var registration = await silo.Listeners().Record("bl-sweep", new ConcurrentQueue<string>());
        Assert.Equal(1, await silo.Subscriptions(Listener, "probe.counted"));

        RuntimeTestHooks.Advance(silo.Services, TimeSpan.FromMinutes(11));
        await ProbeLog.WaitWindowAsync(TimeSpan.FromSeconds(1), ct);
        Assert.Equal(1, await silo.Subscriptions(Listener, "probe.counted"));

        await registration.DisposeAsync();
        await ProbeLog.WaitWindowAsync(TimeSpan.FromSeconds(1), ct);
        RuntimeTestHooks.Advance(silo.Services, TimeSpan.FromMinutes(11));
        await Sessions.Until(async () => await silo.Subscriptions(Listener, "probe.counted") == 0, ct);
        Assert.Equal(0, await silo.Subscriptions(Listener, "probe.counted"));
    }
}

public sealed class BrainListenerPlacementFacts
{
    [Fact]
    public async Task In_two_silos_the_listener_of_a_brain_runs_on_the_brain_affine_silo()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        await using var cluster = await TwoSiloCluster.Start(
            "db-listener-facts",
            orleans =>
            {
                orleans.AddNeuronHosting(typeof(ProbeNeuron).Assembly);
                orleans.Services.AddJournalPayloads(typeof(ProbeNeuron).Assembly);
                orleans.AddRuntimeServices();
            },
            ct);
        foreach (var brain in cluster.BrainsOnBothSilos("lbrain", perSilo: 3))
        {
            var neuron = await NeuronHosting.Get<IProbe>(cluster.First.Services, NeuronId.Parse($"{brain}/probe/one")).Silo();
            var listener = await NeuronHosting.Get<IBrainListenerHost>(cluster.Second.Services, NeuronId.Parse($"{brain}/runtime.listener/{brain}")).Silo();
            Assert.Equal(cluster.SiloOf(brain), listener);
            Assert.Equal(neuron, listener);
        }
    }
}
