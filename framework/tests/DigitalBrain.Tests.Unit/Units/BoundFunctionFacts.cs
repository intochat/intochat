using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Units;

[State("test.sample")]
public sealed record SampleState(int Total = 0)
{
    public SampleState() : this(0) { }
}

[Signal("test.add")]
public sealed record AddSignal(int Amount) : Signal;

public static class SampleSynapseFunctions
{
    [Synapse(typeof(AddSignal), "test.sample")]
    public static SampleState SyncAdd(AddSignal signal, SampleState state) =>
        state with { Total = state.Total + signal.Amount };

    [Synapse(typeof(AddSignal), "test.sample")]
    public static async Task<SampleState> AsyncAdd(AddSignal signal, SampleState state, CancellationToken ct)
    {
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        return state with { Total = state.Total + signal.Amount * 10 };
    }

    [Synapse(typeof(AddSignal), "test.sample")]
    public static SampleState Throwing(AddSignal signal, SampleState state) =>
        throw new InvalidOperationException("boom inside synapse");
}

public sealed class BoundFunctionFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SynapseCatalog Catalog => SynapseCatalog.Scan([typeof(SampleState), typeof(SampleSynapseFunctions)]);

    [Fact]
    public async Task InvokeSynchronousFunctionReturnsMutatedState()
    {
        var desc = Catalog.For("test.sample").First(d => d.Function.Name == nameof(SampleSynapseFunctions.SyncAdd));
        var bound = new BoundFunction(desc);

        var call = new UnitCall(new AddSignal(5), null, null);
        var result = await bound.Invoke(call, new SampleState(10), Ct);

        var next = Assert.IsType<SampleState>(result);
        Assert.Equal(15, next.Total);
    }

    [Fact]
    public async Task InvokeAsyncFunctionAwaitsAndReturnsResult()
    {
        var desc = Catalog.For("test.sample").First(d => d.Function.Name == nameof(SampleSynapseFunctions.AsyncAdd));
        var bound = new BoundFunction(desc);

        var call = new UnitCall(new AddSignal(3), null, null);
        var result = await bound.Invoke(call, new SampleState(10), Ct);

        var next = Assert.IsType<SampleState>(result);
        Assert.Equal(40, next.Total);
    }

    [Fact]
    public async Task InvokeThrowingFunctionUnwrapsTargetInvocationException()
    {
        var desc = Catalog.For("test.sample").First(d => d.Function.Name == nameof(SampleSynapseFunctions.Throwing));
        var bound = new BoundFunction(desc);

        var call = new UnitCall(new AddSignal(1), null, null);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => bound.Invoke(call, new SampleState(0), Ct));

        Assert.Equal("boom inside synapse", ex.Message);
    }
}
