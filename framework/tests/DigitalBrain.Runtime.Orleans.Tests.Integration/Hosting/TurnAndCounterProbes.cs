using System.Collections.Concurrent;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;

internal static class TurnLog
{
    public static readonly ConcurrentDictionary<string, bool> Held = new();
    public static readonly ConcurrentDictionary<string, bool> Noted = new();
}

public interface ITurnProbe
{
    Task Hold(string gate);
    [Interleaves] Task HoldNow(string gate);
    [Interleaves] Task<int> Peek();
    [ReadOnlyCall] Task<int> Read();
    Task<int> Plain();
    Task<int> Flagged(bool interleave);
    [OneWayCall] Task Note(string tag);
    [OneWayCall, Interleaves] Task NoteNow(string tag);
    IAsyncEnumerable<int> Items();
    [Interleaves] IAsyncEnumerable<int> ItemsNow();
}

[InterleavesWhen(nameof(BaseRule))]
public abstract class TurnProbeBase : Neuron, ITurnProbe
{
    private static bool BaseRule(RuntimeInvocation call) => call.Method == nameof(Flagged) && call.Arguments[0].GetBoolean();

    public async Task Hold(string gate)
    {
        TurnLog.Held[gate] = true;
        await ProbeLog.Gate(gate).Task;
    }

    public Task HoldNow(string gate) => Hold(gate);
    public Task<int> Peek() => Task.FromResult(1);
    public Task<int> Read() => Task.FromResult(2);
    public Task<int> Plain() => Task.FromResult(3);
    public Task<int> Flagged(bool interleave) => Task.FromResult(interleave ? 4 : 5);

    public Task Note(string tag)
    {
        TurnLog.Noted[tag] = true;
        return Task.CompletedTask;
    }

    public Task NoteNow(string tag) => Note(tag);

    public async IAsyncEnumerable<int> Items()
    {
        await Task.Yield();
        yield return 6;
    }

    public IAsyncEnumerable<int> ItemsNow() => Items();
}

[Neuron("turn")]
public sealed class TurnProbe : TurnProbeBase;

[Neuron("turn.own"), InterleavesWhen(nameof(OwnRule))]
public sealed class OwnRuleTurnProbe : TurnProbeBase
{
    private static bool OwnRule(RuntimeInvocation call) => call.Method == nameof(Plain);
}

[Neuron("turn.reentrant"), Reentrant]
public sealed class ReentrantTurnProbe : TurnProbeBase;

public sealed record CounterState
{
    public int Value { get; init; }
}

[Signal("probe.counted")]
public sealed record Counted(int Value) : Signal;

[Signal("probe.noted.deep")]
public sealed record Noted(string Text) : Signal;

[Signal("probe.ephemeral"), EphemeralSignal]
public sealed record EphemeralPing(string Message) : Signal;

public interface ICounter
{
    Task<int> Add(int by);
    Task<int> StoreQuiet(int value);
    Task<int> Value();
    Task Note(string text);
    Task PingEphemeral(string message);
    Task Tick(string name, int dueMs);
    Task Remind(string name, int dueMs, int periodMs);
    Task<string> Caller();
    Task<string> AskCaller(string otherKey);
    Task<string> ReadForeign(string publisher);
    Task<long> HistoryLast();
}

internal static class CounterLog
{
    public static readonly ConcurrentDictionary<string, int> Ticks = new();
}

[Neuron("probe.counter", State = "count")]
public sealed class CounterNeuron(ISignalHistory? history = null) : Neuron<CounterState>, ICounter
{
    private readonly ISignalHistory? _history = history;

    public async Task<int> Add(int by)
    {
        var next = State with { Value = State.Value + by };
        await Save(next, new Counted(next.Value));
        return State.Value;
    }

    public async Task<int> StoreQuiet(int value)
    {
        await Store(State with { Value = value });
        return State.Value;
    }

    public Task<int> Value() => Task.FromResult(State.Value);
    public Task Note(string text) => Publish(new Noted(text));
    public Task PingEphemeral(string message) => Publish(new EphemeralPing(message));

    public Task Tick(string name, int dueMs)
    {
        Context.Timers.Start(name, TimeSpan.FromMilliseconds(dueMs), null);
        return Task.CompletedTask;
    }

    public Task Remind(string name, int dueMs, int periodMs)
        => Context.Reminders.Start(name, TimeSpan.FromMilliseconds(dueMs), TimeSpan.FromMilliseconds(periodMs));

    public Task<string> Caller() => Task.FromResult(((IHostNeuronContext)Context).Caller);
    public Task<string> AskCaller(string otherKey) => Get<ICounter>(new NeuronId(Id.Brain, "probe.counter", otherKey)).Caller();

    public async Task<string> ReadForeign(string publisher)
    {
        try
        {
            _ = await (_history ?? throw new InvalidOperationException("ISignalHistory not injected")).Read(NeuronId.Parse(publisher), 0, 10, CancellationToken.None);
            return "read";
        }
        catch (UnauthorizedAccessException) { return "refused"; }
    }

    public async Task<long> HistoryLast() => (await (_history ?? throw new InvalidOperationException("ISignalHistory not injected")).Read(Id, 0, 10, CancellationToken.None)).Last;

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        CounterLog.Ticks.AddOrUpdate($"{Id}:{name}", 1, static (_, count) => count + 1);
        if (name.StartsWith("once", StringComparison.Ordinal)) { await Context.Reminders.Stop(name); }
    }
}

public interface IStatelessSaver
{
    Task Save();
}

[Neuron("probe.stateless.saver"), StatelessNeuron]
public sealed class StatelessSaver : Neuron<CounterState>, IStatelessSaver
{
    public Task Save() => Save(new CounterState { Value = 1 }, new Counted(1));
}
