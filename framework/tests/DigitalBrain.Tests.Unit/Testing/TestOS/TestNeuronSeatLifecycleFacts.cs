using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Neurons;

public sealed record SeatProbeState(int Counter, string Message)
{
    public SeatProbeState() : this(0, string.Empty) { }
}

public sealed record SeatProbeIncremented(int NewValue) : Signal;

public interface ISeatProbe
{
    Task<int> GetCounter();
    Task<string> GetMessage();
    Task Increment(int by, string msg);
    Task ClearSeat();
    Task DirectSave(int val, string msg);
    Task<SeatProbeState?> DirectLoad();
    Task<bool> HasInjectedServices();
    Task<NeuronId> GetInjectedNeuronId();
}

[Neuron("seat-probe")]
public sealed class SeatProbeNeuron(
    IOperations operations,
    IOperationsQuery query,
    ISignalHistory history,
    IConfirmations confirmations) : Neuron<SeatProbeState>, ISeatProbe
{
    public Task<int> GetCounter() => Task.FromResult(State.Counter);
    public Task<string> GetMessage() => Task.FromResult(State.Message);

    public Task Increment(int by, string msg)
    {
        var next = State with { Counter = State.Counter + by, Message = msg };
        return Save(next, new SeatProbeIncremented(next.Counter));
    }

    public Task ClearSeat() => Seat.Clear();

    public Task DirectSave(int val, string msg)
        => Seat.Save(new SeatProbeState(val, msg), [new SeatProbeIncremented(val)]);

    public Task<SeatProbeState?> DirectLoad() => Seat.Load<SeatProbeState>();

    public Task<bool> HasInjectedServices() =>
        Task.FromResult(operations is not null && query is not null && history is not null && confirmations is not null);

    public Task<NeuronId> GetInjectedNeuronId() => Task.FromResult(Id);
}

public sealed class TestNeuronSeatLifecycleFacts
{
    private static readonly BrainId BrainAlpha = new("test-brain-alpha");
    private static readonly BrainId BrainBeta = new("test-brain-beta");
    private static readonly NeuronId ProbeAlpha = new(BrainAlpha, "seat-probe", "alpha-1");
    private static readonly NeuronId ProbeBeta = new(BrainBeta, "seat-probe", "beta-1");

    private static OS CreateTestOS()
    {
        var os = OS.Local().Register(typeof(TestNeuronSeatLifecycleFacts).Assembly);
        os.Confirmations.ApproveAll();
        return os;
    }

    [Fact]
    public async Task NeuronServices_ConstructorInjection_AllFourCoreServicesInjected()
    {
        using var platform = TestStamp.Kernel();
        await using var os = CreateTestOS();
        var probe = os.Get<ISeatProbe>(ProbeAlpha);

        await os.Activate(ProbeAlpha);
        await os.Idle();

        Assert.True(await probe.HasInjectedServices(), "All 4 DI services must be resolved.");
        Assert.Equal(ProbeAlpha, await probe.GetInjectedNeuronId());
    }

    [Fact]
    public async Task INeuronSeat_TestNeuronContext_LoadSaveClearLifecycleAcrossRestarts()
    {
        using var platform = TestStamp.Kernel();
        await using var os = CreateTestOS();
        var probe = os.Get<ISeatProbe>(ProbeAlpha);

        await os.Activate(ProbeAlpha);
        await os.Idle();
        Assert.Equal((0, string.Empty), (await probe.GetCounter(), await probe.GetMessage()));

        await probe.Increment(5, "first-step");
        await os.Idle();
        Assert.Equal((5, "first-step"), (await probe.GetCounter(), await probe.GetMessage()));

        await RestartAndActivateAsync(os, ProbeAlpha);
        Assert.Equal((5, "first-step"), (await probe.GetCounter(), await probe.GetMessage()));
        await AssertClearAndDirectSaveAcrossRestartAsync(os, probe);
    }

    private static async Task AssertClearAndDirectSaveAcrossRestartAsync(DigitalBrain.Testing.TestOS os, ISeatProbe probe)
    {
        await probe.ClearSeat();
        await os.Idle();
        Assert.Null(await probe.DirectLoad());

        await RestartAndActivateAsync(os, ProbeAlpha);
        Assert.Equal((0, string.Empty), (await probe.GetCounter(), await probe.GetMessage()));

        await probe.DirectSave(42, "resurrected");
        await os.Idle();
        var reloaded = await probe.DirectLoad();
        Assert.NotNull(reloaded);
        Assert.Equal((42, "resurrected"), (reloaded.Counter, reloaded.Message));
    }

    [Fact]
    public async Task NeuronServices_CrossActivationAndCrossBrainIsolation_NoStateLeak()
    {
        using var platform = TestStamp.Kernel();
        await using var os = CreateTestOS();
        var probeAlpha = os.Get<ISeatProbe>(ProbeAlpha);
        var probeBeta = os.Get<ISeatProbe>(ProbeBeta);
        await os.Activate(ProbeAlpha);
        await os.Activate(ProbeBeta);
        await os.Idle();

        await probeAlpha.Increment(10, "alpha-data");
        await os.Idle();
        Assert.Equal((10, "alpha-data"), (await probeAlpha.GetCounter(), await probeAlpha.GetMessage()));
        Assert.Equal((0, string.Empty), (await probeBeta.GetCounter(), await probeBeta.GetMessage()));

        await probeBeta.Increment(25, "beta-data");
        await os.Idle();
        Assert.Equal((10, 25), (await probeAlpha.GetCounter(), await probeBeta.GetCounter()));

        await probeAlpha.ClearSeat();
        await os.Idle();
        Assert.Null(await probeAlpha.DirectLoad());
        var betaState = await probeBeta.DirectLoad();
        Assert.NotNull(betaState);
        Assert.Equal((25, "beta-data"), (betaState.Counter, betaState.Message));
    }

    private static async Task RestartAndActivateAsync(OS os, NeuronId id)
    {
        await os.Restart();
        await os.Activate(id);
        await os.Idle();
    }
}
