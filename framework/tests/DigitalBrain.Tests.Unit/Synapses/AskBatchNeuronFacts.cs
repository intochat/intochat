using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Tests.Unit.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Synapses;

internal sealed class FakeAsks : IAsks
{
    public List<AskSettlement> Settlements { get; } = [];
    public List<AskProgressReport> ProgressReports { get; } = [];
    public List<AskLeaseRenewal> Renewals { get; } = [];
    public int Woken { get; private set; }

    public Task Attach(CancellationToken ct) => Task.CompletedTask;

    public Task Detach(CancellationToken ct) => Task.CompletedTask;

    public Task Renew(AskLeaseRenewal renewal)
    {
        Renewals.Add(renewal);
        return Task.CompletedTask;
    }

    public Task ReportProgress(AskProgressReport report)
    {
        ProgressReports.Add(report);
        return Task.CompletedTask;
    }

    public Task Settled(AskSettlement settlement)
    {
        Settlements.Add(settlement);
        return Task.CompletedTask;
    }

    public Task Wake()
    {
        Woken++;
        return Task.CompletedTask;
    }
}

internal sealed class FakeTargetUnit : IUnit
{
    public Func<Ask, CancellationToken, Task<Answer>> OnHandle { get; set; } =
        static (ask, _) => Task.FromResult(new Answer(ask.Slot, ask.Operation, ask.Key, AnswerStatus.Ok, ask.Arguments, null, 0));

    public Task<Answer> Handle(Ask ask, CancellationToken ct) => OnHandle(ask, ct);
}

public sealed class AskBatchNeuronFacts
{
    private static readonly NeuronId Id = new(new BrainId("alice"), "unit.ask.batch", "asker~b1");
    private static readonly NeuronId AsksId = new(Id.Brain, "unit.asks", "asker");
    private static readonly NeuronId TargetUnitId = new(Id.Brain, "target", "default");

    public AskBatchNeuronFacts()
    {
        Context.Neurons[AsksId] = Asks;
        Context.Neurons[TargetUnitId] = TargetUnit;
    }

    private RecordingContext Context { get; } = new(Id) { Caller = DigitalBrain.Access.Caller.OfKernel(Id.Brain, AsksId) };
    private FakeAsks Asks { get; } = new();
    private FakeTargetUnit TargetUnit { get; } = new();
    private SynapseCatalogSource Catalog { get; } = new(SynapseCatalog.Scan([typeof(WeekSpend), typeof(Registered)]));

    private static Ask Ask(string key = "k") => new("u.target", "Get", JsonElement.Parse("""{"id":"1"}"""), key);

    private AskBatchNeuron Attach(RecordingContext? context = null)
    {
        var neuron = new AskBatchNeuron(Catalog);
        NeuronAttachment.Attach(neuron, context ?? Context);
        return neuron;
    }

    private async Task<AskSettlement> One(Func<Ask, Ask>? change = null)
    {
        var context = new RecordingContext(Id)
        {
            Caller = DigitalBrain.Access.Caller.OfKernel(Id.Brain, AsksId),
            Neurons =
            {
                [AsksId] = Asks,
                [TargetUnitId] = TargetUnit,
            },
        };
        var batch = Attach(context);
        var ask = Ask();
        await batch.Put("asker", [change is null ? ask : change(ask)]);
        var before = Asks.Settlements.Count;
        await batch.Run(0, 1);
        Assert.Equal(before + 1, Asks.Settlements.Count);
        return Asks.Settlements[^1];
    }

    [Fact]
    public async Task PutStoresOnceAndAllReturnsTheAsks()
    {
        var batch = Attach();
        await batch.Put("asker", [Ask("k1"), Ask("k2")]);
        await batch.Put("asker", [Ask("other")]);

        Assert.Single(Context.Writes);
        Assert.Equal(["k1", "k2"], (await batch.All()).Select(a => a.Key));
    }

    [Fact]
    public async Task RunCallsTheUnitTargetAndReportsOk()
    {
        var s = await One();
        Assert.Equal(("b1", 0, 1, "u.target", "Get", "k", false), (s.Batch, s.Index, s.Attempt, s.Slot, s.Operation, s.Key, s.Repeatable));
        Assert.Equal((AnswerStatus.Ok, """{"id":"1"}""", null, false), (s.Status, s.Result.GetRawText(), s.Error, s.Transient));
    }

    [Fact]
    public async Task ANonUnitSlotIsRefused()
    {
        var s = await One(a => a with { Slot = "gone" });
        Assert.Equal((AnswerStatus.Refused, "slot-dropped", false), (s.Status, s.Error, s.Transient));
    }

    [Fact]
    public async Task ATargetExceptionIsFailedAndTransient()
    {
        TargetUnit.OnHandle = (_, _) => throw new InvalidOperationException("down");
        var s = await One();
        Assert.Equal((AnswerStatus.Failed, "down", true), (s.Status, s.Error, s.Transient));
    }

    [Fact]
    public async Task ABindingExceptionIsFailedAndNotTransient()
    {
        TargetUnit.OnHandle = (_, _) => throw new BindingException("Nope");
        var s = await One(a => a with { Operation = "Nope" });
        Assert.Equal((AnswerStatus.Failed, false), (s.Status, s.Transient));
        Assert.StartsWith("bad-arguments", s.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATimeoutIsUnknownForACommandAndFailedForARepeatableAsk()
    {
        TargetUnit.OnHandle = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return default!;
        };
        var command = await One(a => a with { Timeout = TimeSpan.FromMilliseconds(50) });
        var repeatable = await One(a => a with { Timeout = TimeSpan.FromMilliseconds(50), Repeatable = true });

        Assert.Equal((AnswerStatus.Unknown, "timeout", true), (command.Status, command.Error, command.Transient));
        Assert.Equal((AnswerStatus.Failed, "timeout", true), (repeatable.Status, repeatable.Error, repeatable.Transient));
    }

    [Fact]
    public async Task RunOnADroppedStoreReportsNothing()
    {
        var batch = Attach();
        await batch.Put("asker", [Ask("k")]);
        await batch.Drop();
        await batch.Run(0, 1);

        Assert.Empty(Asks.Settlements);
    }

    [Fact]
    public async Task ATargetOwnCancellationAndLongMessageSettleFailedTransientCappedAtFiveHundred()
    {
        TargetUnit.OnHandle = (_, _) => Task.FromException<Answer>(new OperationCanceledException(new string('x', 600)));
        var s = await One();
        Assert.Equal((AnswerStatus.Failed, 500, true), (s.Status, s.Error?.Length, s.Transient));

        var reloaded = Attach();
        Context.Store(new AskBatchState("asker", [Ask("reloaded")]));
        await NeuronAttachment.Activate(reloaded, TestContext.Current.CancellationToken);
        await reloaded.Run(5, 1);
        Assert.Single(Asks.Settlements);
        Assert.Equal(["reloaded"], (await reloaded.All()).Select(a => a.Key));
    }

    [Fact]
    public async Task PutRunAndDropEnforceOwningAsksCallerViaWhenStamped()
    {
        var batch = Attach();
        Context.Caller = new DigitalBrain.Access.Caller(
            new DigitalBrain.Access.Actor.Kernel(),
            Id.Brain,
            via: new NeuronId(Id.Brain, "rogue", "default"),
            inside: true);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => batch.Put("asker", [Ask("k1")]));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => batch.Run(0, 1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => batch.Drop());

        Context.Caller = new DigitalBrain.Access.Caller(
            new DigitalBrain.Access.Actor.Kernel(),
            Id.Brain,
            via: AsksId,
            inside: true);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => batch.Put("other", [Ask("k1")]));
        await batch.Put("asker", [Ask("k1")]);
        await batch.Run(0, 1);
        Assert.Single(Asks.Settlements);
        await batch.Drop();
        Assert.Empty(await batch.All());
    }
}
