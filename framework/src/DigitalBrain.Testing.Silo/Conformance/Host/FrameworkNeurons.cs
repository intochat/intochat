using System.Collections.Concurrent;
using DigitalBrain.Contracts;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing.Conformance.Host;

[Module("framework-e2e")]
public sealed class FrameworkModule : Module
{
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}

[Signal("e2e.number")]
public sealed record Number(int Value) : Signal;

[Signal("e2e.reacted")]
public sealed record Reacted(string Item) : Signal;

public sealed record SourceState
{
    public int Count { get; init; }
}

public interface ISource
{
    Task Emit(int value);
    Task<int> Count();
}

[Neuron("e2e.source", State = "source")]
public sealed class SourceNeuron : Neuron<SourceState>, ISource
{
    public Task Emit(int value) => Save(State with { Count = State.Count + 1 }, [new Number(value)]);
    public Task<int> Count() => Task.FromResult(State.Count);
}

public sealed record ListenerState
{
    public IReadOnlyList<string> Heard { get; init; } = [];
}

public interface IListener
{
    Task Follow(string source);
    Task<string[]> Heard();
}

[Neuron("e2e.listener", State = "heard")]
public sealed class ListenerNeuron : Neuron<ListenerState>, IListener
{
    public Task Follow(string source) => Context.Wires.Ensure<Number>(NeuronId.Parse(source));
    public Task<string[]> Heard() => Task.FromResult(State.Heard.ToArray());

    [On]
    public Task On(Number signal) => Record("n:" + signal.Value);

    [On]
    public Task On(Gap gap) => Record($"gap:{gap.From}-{gap.To}");

    private Task Record(string item) => Save(State with { Heard = [.. State.Heard, item] }, [new Reacted(item)]);
}

internal static class Turns
{
    private static readonly ConcurrentDictionary<string, int> Running = new();
    private static readonly ConcurrentDictionary<string, int> Most = new();
    private static readonly ConcurrentDictionary<string, int> Met = new();
    private static readonly ConcurrentDictionary<string, int> Ticked = new();

    public static int MostConcurrent(string id) => Most.GetValueOrDefault(id);
    public static int Ticks(string id) => Ticked.GetValueOrDefault(id);

    public static async Task Inside(string id, TimeSpan hold)
    {
        var now = Running.AddOrUpdate(id, 1, static (_, n) => n + 1);
        _ = Most.AddOrUpdate(id, now, (_, seen) => Math.Max(seen, now));
        try { await Task.Delay(hold); }
        finally { _ = Running.AddOrUpdate(id, 0, static (_, n) => n - 1); }
    }

    public static async Task<int> Meet(string id)
    {
        _ = Met.AddOrUpdate(id, 1, static (_, n) => n + 1);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Met.GetValueOrDefault(id) < 2 && !limit.IsCancellationRequested)
        {
            try { _ = await timer.WaitForNextTickAsync(limit.Token); }
            catch (OperationCanceledException) { break; }
        }
        return Met.GetValueOrDefault(id);
    }

    public static void Tick(string id) => _ = Ticked.AddOrUpdate(id, 1, static (_, n) => n + 1);
}

public interface ITurns
{
    Task Busy();

    [Interleaves]
    Task<int> Meet();

    Task Arm(int dueMs);
}

[Neuron("e2e.turns")]
public sealed class TurnNeuron : Neuron, ITurns
{
    public Task Busy() => Turns.Inside(Id.ToString(), TimeSpan.FromMilliseconds(400));
    public Task<int> Meet() => Turns.Meet(Id.ToString());

    public Task Arm(int dueMs)
    {
        Context.Timers.Start("tick", TimeSpan.FromMilliseconds(dueMs), null);
        return Task.CompletedTask;
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        await Turns.Inside(Id.ToString(), TimeSpan.FromMilliseconds(100));
        Turns.Tick(Id.ToString());
    }
}
