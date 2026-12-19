using DigitalBrain.Neurons;
using System.Collections.Concurrent;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using DigitalBrain.Hosting;
using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;

internal static class Heard
{
    public static readonly ConcurrentDictionary<string, ConcurrentQueue<string>> Items = new();
    public static readonly ConcurrentDictionary<string, int> Booms = new();

    public static void Add(string listener, string item) => Items.GetOrAdd(listener, static _ => new()).Enqueue(item);

    public static string[] Of(string listener) => Items.TryGetValue(listener, out var queue) ? [.. queue] : [];

    public static Task Until(string listener, int count, CancellationToken ct, int seconds = 20)
        => AsyncWait.EventuallyAsync(() => Of(listener).Length >= count, TimeSpan.FromSeconds(seconds), ct: ct);
}

public interface IListener
{
    Task Follow(string source);

    Task FollowNotes(string source);

    Task Unfollow(string source);

    Task<int> Ping();
}

[Neuron("probe.listener")]
public sealed class ListenerNeuron : Neuron, IListener
{
    public Task Follow(string source) => Context.Wires.Ensure<Counted>(NeuronId.Parse(source));

    public Task FollowNotes(string source) => Context.Wires.Ensure<Noted>(NeuronId.Parse(source));

    public Task Unfollow(string source) => Context.Wires.Remove(NeuronId.Parse(source));

    public Task<int> Ping() => Task.FromResult(1);

    [On]
    public Task On(Counted signal)
    {
        Heard.Add(Id.ToString(), "counted:" + signal.Value);
        return Task.CompletedTask;
    }

    [On]
    public Task On(Noted signal, CancellationToken cancellationToken)
    {
        if (signal.Text.StartsWith("boom", StringComparison.Ordinal) && Heard.Booms.AddOrUpdate(Id.ToString(), 1, static (_, n) => n + 1) == 1)
        {
            throw new InvalidOperationException("boom");
        }
        Heard.Add(Id.ToString(), "noted:" + signal.Text);
        return Task.CompletedTask;
    }

    [On]
    public Task On(Gap gap)
    {
        Heard.Add(Id.ToString(), $"gap:{gap.From}-{gap.To}");
        return Task.CompletedTask;
    }
}

[Neuron("probe.stateless.listener"), StatelessNeuron]
public sealed class StatelessListener : Neuron, IListener
{
    public Task Follow(string source) => Context.Wires.Ensure<Counted>(NeuronId.Parse(source));

    public Task FollowNotes(string source) => Context.Wires.Ensure<Noted>(NeuronId.Parse(source));

    public Task Unfollow(string source) => Context.Wires.Remove(NeuronId.Parse(source));

    public Task<int> Ping() => Task.FromResult(1);
}

public interface IGuarded
{
    Task<int> Add(int by);
}

[Neuron("probe.guarded", State = "count")]
public sealed class GuardedNeuron : Neuron<CounterState>, IGuarded
{
    public async Task<int> Add(int by)
    {
        await Save(State with { Value = State.Value + by }, new Counted(State.Value + by));
        return State.Value;
    }

    protected override async Task AdmitSynapse(NeuronId subscriber, IReadOnlyList<Type> signals)
    {
        await base.AdmitSynapse(subscriber, signals);
        if (!subscriber.Key.StartsWith("ok", StringComparison.Ordinal)) { throw new UnauthorizedAccessException($"{subscriber} is not admitted."); }
    }
}

public class SynapseSilo : IAsyncLifetime
{
    private readonly TempHome _home = new();
    private IInProcessHost? _host;

    protected virtual IReadOnlyDictionary<string, string?> Configuration { get; } = new Dictionary<string, string?>();

    protected virtual Action<IServiceCollection>? ConfigureServices => null;

    public IServiceProvider Services => (_host ?? throw new InvalidOperationException("Not started.")).Services;

    public string Home => _home.Path;

    public T Get<T>(string id) where T : class => NeuronHosting.Get<T>(Services, NeuronId.Parse(id));

    public Task Restart(CancellationToken ct) => _host!.Restart(ct);

    public DigitalBrain.Kernel.ISignalHistory History(string brain) => Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For(brain);

    internal SynapseCounters Counters => Services.GetRequiredService<SynapseCounters>();

    internal PublishFaults Faults => Services.GetRequiredService<PublishFaults>();

    public Task<int> Subscriptions(string listener, string alias)
    {
        var id = NeuronId.Parse(listener);
        var journal = Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For(id.Brain.Value);
        var sub = journal.Subscriptions.Of(id);
        if (sub is null) { return Task.FromResult(0); }
        return Task.FromResult(sub.Entries.Count(e => e.Aliases.Contains(alias) || e.IsBrainWide));
    }

    internal Task Nudge(string publisher, long sequence, string alias)
    {
        var id = NeuronId.Parse(publisher);
        var journal = Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For(id.Brain.Value);
        var position = journal.PositionAt(id, sequence);
        journal.Fanout?.Appended(id, [alias], position);
        return Task.CompletedTask;
    }

    public Task DeactivateAll() => Services.GetRequiredService<IGrainFactory>().GetGrain<IManagementGrain>(0).ForceActivationCollection(TimeSpan.Zero);

    public async ValueTask InitializeAsync()
        => _host = await new LocalSiloHostFactory(new Stores(), ConfigureServices).Start(
            new InProcessHostOptions { Home = _home.Path, Modules = [typeof(HostingModule)], Configuration = Configuration }, CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_host is not null) { await _host.DisposeAsync(); }
        }
        finally
        {
            _home.Dispose();
            GC.SuppressFinalize(this);
        }
    }

    private sealed class Stores : IClusterStoreRegistration
    {
        public void Register(ISiloBuilder silo) => silo.AddBrainStorage(typeof(HostingModule).Assembly);
    }
}

public sealed class ShortRetentionSilo : SynapseSilo
{
    protected override IReadOnlyDictionary<string, string?> Configuration { get; } = new Dictionary<string, string?>
    {
        [RuntimeOptions.Default.RetentionSection + ":HistoryWindowSignals"] = "2",
        [RuntimeOptions.Default.RetentionSection + ":HistoryWindowAge"] = "00:00:00",
        [RuntimeOptions.Default.RetentionSection + ":StaleCursorAfter"] = "00:00:00",
    };
}
