using OS = DigitalBrain.Testing.TestOS;

using DigitalBrain.Contracts;

namespace DigitalBrain.Testing.Tests.Unit.Hosting;

public sealed class TurnFacts
{
    private static readonly BrainId Brain = new("ada");

    internal static (OS Os, Probe Probe) NewHarness()
    {
        var probe = new Probe();
        var os = OS.Local(options => options.Services = probe);
        os.Register(typeof(TurnProbe).Assembly);
        return (os, probe);
    }

    internal static NeuronId Id(string type, string key = "one") => new(Brain, type, key);

    internal static async Task RunCase(Func<OS, Probe, Task> body)
    {
        var (os, probe) = NewHarness();
        await using (os)
        {
            await body(os, probe);
        }
    }

    internal static async Task YieldTurnQueueAsync()
    {
        for (var i = 0; i < 4; i++)
        {
            await Task.Yield();
        }
    }

    [Fact]
    public async Task TurnSchedulingInterleavingJournalTimersAndDeactivation()
    {
        await RunCase((os, _) => Get_activates_the_registered_class_once_per_id_and_calls_through_the_proxy(os));
        await RunCase(A_plain_call_waits_for_the_turn_while_Interleaves_and_ReadOnlyCall_run_inside_it);
        await RunCase(InterleavesWhen_interleaves_exactly_when_its_inherited_predicate_is_true);
        await RunCase(A_Reentrant_class_interleaves_every_call);
        await RunCase((os, _) => Save_writes_state_and_signal_as_one_journal_entry_and_state_survives_deactivation(os));
        await RunCase(Timers_and_reminders_fire_as_turns_on_Advance_and_a_reminder_survives_deactivation);
        await RunCase(Deactivate_runs_OnDeactivate_after_the_current_turn_and_Idle_waits_for_every_turn);
        await RunCase((os, _) => Get_of_another_brain_throws_before_activation_and_an_unregistered_type_throws_with_its_name(os));
    }

    private static async Task Get_activates_the_registered_class_once_per_id_and_calls_through_the_proxy(OS os)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = os.Get<ITurnProbe>(id);

        Assert.IsType<Invocation.NeuronProxy>(probe, exactMatch: false);
        Assert.Equal("hello", await probe.Echo("hello"));
        Assert.Equal("again", await probe.Echo("again"));
        Assert.Equal(1, await probe.Activations());
        Assert.Equal(1, await os.Get<ITurnProbe>(Id("turn.probe", "two")).Activations());
    }

    private static async Task A_plain_call_waits_for_the_turn_while_Interleaves_and_ReadOnlyCall_run_inside_it(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(Id("turn.probe"));
        var first = probe.Hold("a");
        await probeLog.Reached("a");
        var second = probe.Hold("b");
        Assert.Equal("quick", await probe.Quick("quick"));
        Assert.Equal("look", await probe.Look("look"));
        await YieldTurnQueueAsync();
        Assert.DoesNotContain("start:b", probeLog.Log);

        probeLog.Open("a");
        probeLog.Open("b");
        await Task.WhenAll(first, second);
        Assert.Equal(["start:a", "quick:quick", "look:look", "end:a", "start:b", "end:b"], probeLog.Log);
    }

    private static async Task InterleavesWhen_interleaves_exactly_when_its_inherited_predicate_is_true(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(Id("turn.when"));
        var held = probe.Hold("held");
        await probeLog.Reached("held");

        var quick = probe.Hold("quick");
        await probeLog.Reached("quick");
        var plain = probe.Hold("plain");
        await YieldTurnQueueAsync();
        Assert.DoesNotContain("start:plain", probeLog.Log);

        probeLog.Open("quick");
        probeLog.Open("held");
        probeLog.Open("plain");
        await Task.WhenAll(held, quick, plain);
        Assert.True(probeLog.Log.ToList().IndexOf("start:plain") > probeLog.Log.ToList().IndexOf("end:held"));
    }

    private static async Task A_Reentrant_class_interleaves_every_call(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(Id("turn.reentrant"));
        var first = probe.Hold("a");
        await probeLog.Reached("a");
        var second = probe.Hold("b");
        await probeLog.Reached("b");

        probeLog.Open("a");
        probeLog.Open("b");
        await Task.WhenAll(first, second);
        Assert.Equal(["start:a", "start:b"], probeLog.Log.Take(2));
    }

    private static async Task Save_writes_state_and_signal_as_one_journal_entry_and_state_survives_deactivation(OS os)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = os.Get<ITurnProbe>(id);
        await probe.Count(2);
        await probe.Count(3);

        var journal = os.Journal(Brain);
        Assert.Equal(2, journal.Saves);
        Assert.Equal([new Counted(2), new Counted(5)], journal.Signals(id).Select(entry => entry.Signal));
        Assert.Equal([1L, 2L], journal.Signals(id).Select(entry => entry.Sequence));

        await os.Deactivate(id);
        Assert.False(os.IsActive(id));
        Assert.Equal(5, await probe.Total());
        Assert.Equal(2, await probe.Activations());
    }

    private static async Task Timers_and_reminders_fire_as_turns_on_Advance_and_a_reminder_survives_deactivation(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = os.Get<ITurnProbe>(id);
        await probe.StartTimers();

        os.Clock.Advance(TimeSpan.FromSeconds(1));
        await os.Idle();
        Assert.Equal(["fired:tick"], probeLog.Log);

        await os.Deactivate(id);
        os.Clock.Advance(TimeSpan.FromSeconds(9));
        await os.Idle();

        Assert.Equal(["fired:tick", "deactivated:Requested", "fired:remind"], probeLog.Log);
        Assert.True(os.IsActive(id));
        Assert.Equal(2, await probe.Activations());
    }

    private static async Task Deactivate_runs_OnDeactivate_after_the_current_turn_and_Idle_waits_for_every_turn(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = os.Get<ITurnProbe>(id);
        var held = probe.Hold("d");
        await probeLog.Reached("d");
        var deactivated = os.Deactivate(id);
        var idle = os.Idle();

        await YieldTurnQueueAsync();
        Assert.False(idle.IsCompleted);
        Assert.DoesNotContain("deactivated:Requested", probeLog.Log);

        probeLog.Open("d");
        await held;
        await deactivated;
        await idle;
        Assert.Equal(["start:d", "end:d", "deactivated:Requested"], probeLog.Log);
        Assert.False(os.IsActive(id));
    }

    private static async Task Get_of_another_brain_throws_before_activation_and_an_unregistered_type_throws_with_its_name(OS os)
    {
        using var platform = TestStamp.Kernel();
        var other = new NeuronId(new BrainId("bob"), "turn.probe", "one");
        var probe = os.Get<ITurnProbe>(Id("turn.probe"));

        await Assert.ThrowsAsync<ArgumentException>(() => probe.Call(other));
        Assert.False(os.IsActive(other));

        var error = Assert.Throws<InvalidOperationException>(() => os.Get<ITurnProbe>(Id("missing.type")));
        Assert.Contains("missing.type", error.Message, StringComparison.Ordinal);
    }
}
