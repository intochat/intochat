using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;

internal static class ProbeLog
{
    public static readonly ConcurrentDictionary<string, int> Touched = new();
    public static readonly ConcurrentDictionary<string, bool> Cancelled = new();
    public static readonly ConcurrentDictionary<string, bool> WaitingCancel = new();
    public static readonly ConcurrentDictionary<string, bool> StreamStopped = new();
    public static readonly ConcurrentDictionary<string, bool> Fired = new();
    public static readonly ConcurrentDictionary<string, TaskCompletionSource> Gates = new();

    public static TaskCompletionSource Gate(string id) => Gates.GetOrAdd(id, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    public static Task Until(Func<bool> condition, CancellationToken ct)
        => AsyncWait.EventuallyAsync(condition, TimeSpan.FromSeconds(10), ct: ct);

    public static async Task WaitWindowAsync(TimeSpan duration, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(duration);
        await timer.WaitForNextTickAsync(ct);
    }
}

[NeuronAlias("test.probe")]
public interface IProbe
{
    Task Touch();
    Task<int> Add(int a, int b);
    ValueTask<string> Echo(string text);
    ValueTask Nothing();
    Task<bool> WaitCancelled(CancellationToken cancellationToken);
    IAsyncEnumerable<int> Count(CancellationToken cancellationToken);
    [OneWayCall] Task Fire();
    [CallTimeout(1000)] Task Slow();
    Task<string> Key();
    Task<string> Caller();
    Task<string> Silo();
    Task<string> AskCaller(string otherKey);
}

[Neuron("probe")]
public sealed class ProbeNeuron : Neuron, IProbe
{
    private string Me => Id.ToString();

    public Task Touch()
    {
        ProbeLog.Touched.AddOrUpdate(Me, 1, static (_, count) => count + 1);
        return Task.CompletedTask;
    }

    public Task<int> Add(int a, int b) => Task.FromResult(a + b);
    public ValueTask<string> Echo(string text) => ValueTask.FromResult(text + "@" + Me);
    public ValueTask Nothing() => ValueTask.CompletedTask;

    public async Task<bool> WaitCancelled(CancellationToken cancellationToken)
    {
        try
        {
            ProbeLog.WaitingCancel[Me] = true;
            await AsyncWait.UntilCancelledAsync(cancellationToken);
            return false;
        }
        catch (OperationCanceledException)
        {
            ProbeLog.Cancelled[Me] = true;
            throw;
        }
    }

    public async IAsyncEnumerable<int> Count([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            for (var i = 0; ; i++)
            {
                yield return i;
                await timer.WaitForNextTickAsync(cancellationToken);
            }
        }
        finally { ProbeLog.StreamStopped[Me] = true; }
    }

    public async Task Fire()
    {
        await ProbeLog.Gate(Me).Task;
        ProbeLog.Fired[Me] = true;
    }

    public async Task Slow()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        await timer.WaitForNextTickAsync();
    }

    public Task<string> Key() => Task.FromResult(Me);
    public Task<string> Caller() => Task.FromResult(((IHostNeuronContext)Context).Caller);
    public Task<string> Silo() => Task.FromResult(((IHostNeuronContext)Context).Silo);
    public Task<string> AskCaller(string otherKey) => Get<IProbe>(new NeuronId(Id.Brain, "probe", otherKey)).Caller();
}

public interface IStatelessProbe
{
    Task<int> Busy();
}

[Neuron("probe.stateless"), StatelessNeuron]
public sealed class StatelessProbe : Neuron, IStatelessProbe
{
    private static int _running;
    private static int _most;

    public static int MostConcurrent => Volatile.Read(ref _most);

    public async Task<int> Busy()
    {
        var now = Interlocked.Increment(ref _running);
        int seen;
        while ((seen = Volatile.Read(ref _most)) < now && Interlocked.CompareExchange(ref _most, now, seen) != seen) { }
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(300));
        await timer.WaitForNextTickAsync();
        Interlocked.Decrement(ref _running);
        return RuntimeHelpers.GetHashCode(this);
    }
}

internal static class Calls
{
    public static RuntimeInvocation Of(string behavior, string key, string method)
        => new(behavior, NeuronProxy.ContractName(typeof(IProbe)), key, method, []);
}
