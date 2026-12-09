using OS = DigitalBrain.Testing.TestOS;

using DigitalBrain.Contracts;

namespace DigitalBrain.Testing.Tests.Unit.Hosting;

// 04-08 Task 1: TestOS turn semantics, plus the ported os InMemoryRuntimeFacts and DeferFacts behaviours (Watch facts are gone with Phase 4).
public sealed class TurnFacts
{
    private static readonly BrainId Brain = new("ada");
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(100);

    private static (OS Os, Probe Probe) NewHarness()
    {
        var probe = new Probe();
        var os = OS.Local(options => options.Services = probe);
        os.Register(typeof(TurnProbe).Assembly);
        return (os, probe);
    }

    private static NeuronId Id(string type, string key = "one") => new(Brain, type, key);

    [Fact]
    public async Task TurnSchedulingInterleavingJournalTimersAndDeactivation()
    {
        await RunCase((os, probe) => Get_activates_the_registered_class_once_per_id_and_calls_through_the_proxy(os));
        await RunCase(A_plain_call_waits_for_the_turn_while_Interleaves_and_ReadOnlyCall_run_inside_it);
        await RunCase(InterleavesWhen_interleaves_exactly_when_its_inherited_predicate_is_true);
        await RunCase(A_Reentrant_class_interleaves_every_call);
        await RunCase((os, _) => Save_writes_state_and_signal_as_one_journal_entry_and_state_survives_deactivation(os));
        await RunCase(Timers_and_reminders_fire_as_turns_on_Advance_and_a_reminder_survives_deactivation);
        await RunCase(Deactivate_runs_OnDeactivate_after_the_current_turn_and_Idle_waits_for_every_turn);
        await RunCase((os, _) => Get_of_another_brain_throws_before_activation_and_an_unregistered_type_throws_with_its_name(os));
    }

    [Fact]
    public async Task OneWayFifoConcurrencyCallCyclesAndDeferredWork()
    {
        await RunCase(A_one_way_call_returns_at_once_and_runs_behind_the_turn);
        await RunCase(Consecutive_one_way_calls_execute_in_strict_fifo_order);
        await RunCase(One_hundred_consecutive_one_way_calls_execute_in_strict_fifo_order);
        await RunCase(One_hundred_consecutive_one_way_calls_from_distinct_threadpool_threads_execute_in_strict_fifo_order);
        await RunCase(One_hundred_concurrent_one_way_tasks_execute_all_turns_without_loss);
        await RunCase((os, _) => A_call_cycle_fails_at_the_call_timeout_on_the_TestOS_clock_instead_of_hanging(os));
        await RunCase(A_deactivation_that_throws_still_releases_the_turn);
        await RunCase(A_periodic_timer_ticks_on_each_Advance_and_stops_with_the_activation);
        await RunCase(Deferred_work_runs_after_the_turn_ends);
    }

    private static async Task RunCase(Func<OS, Probe, Task> body)
    {
        var (os, probe) = NewHarness();
        await using (os)
        {
            await body(os, probe);
        }
    }

    private static async Task Get_activates_the_registered_class_once_per_id_and_calls_through_the_proxy(OS _os)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = _os.Get<ITurnProbe>(id);

        Assert.IsType<Invocation.NeuronProxy>(probe, exactMatch: false);
        Assert.Equal("hello", await probe.Echo("hello"));
        Assert.Equal("again", await probe.Echo("again"));
        Assert.Equal(1, await probe.Activations());
        Assert.Equal(1, await _os.Get<ITurnProbe>(Id("turn.probe", "two")).Activations());
    }

    // Behaviour 2: one turn at a time, and the neutral attributes interleave.
    private static async Task A_plain_call_waits_for_the_turn_while_Interleaves_and_ReadOnlyCall_run_inside_it(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.probe"));
        var first = probe.Hold("a");
        await _probe.Reached("a");
        var second = probe.Hold("b");
        Assert.Equal("quick", await probe.Quick("quick"));
        Assert.Equal("look", await probe.Look("look"));
        await Task.Delay(Settle, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("start:b", _probe.Log);

        _probe.Open("a");
        _probe.Open("b");
        await Task.WhenAll(first, second);
        Assert.Equal(["start:a", "quick:quick", "look:look", "end:a", "start:b", "end:b"], _probe.Log);
    }

    private static async Task InterleavesWhen_interleaves_exactly_when_its_inherited_predicate_is_true(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.when"));
        var held = probe.Hold("held");
        await _probe.Reached("held");

        var quick = probe.Hold("quick");
        await _probe.Reached("quick");
        var plain = probe.Hold("plain");
        await Task.Delay(Settle, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("start:plain", _probe.Log);

        _probe.Open("quick");
        _probe.Open("held");
        _probe.Open("plain");
        await Task.WhenAll(held, quick, plain);
        Assert.True(_probe.Log.ToList().IndexOf("start:plain") > _probe.Log.ToList().IndexOf("end:held"));
    }

    private static async Task A_Reentrant_class_interleaves_every_call(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.reentrant"));
        var first = probe.Hold("a");
        await _probe.Reached("a");
        var second = probe.Hold("b");
        await _probe.Reached("b");

        _probe.Open("a");
        _probe.Open("b");
        await Task.WhenAll(first, second);
        Assert.Equal(["start:a", "start:b"], _probe.Log.Take(2));
    }

    // Behaviour 3
    private static async Task Save_writes_state_and_signal_as_one_journal_entry_and_state_survives_deactivation(OS _os)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = _os.Get<ITurnProbe>(id);
        await probe.Count(2);
        await probe.Count(3);

        var journal = _os.Journal(Brain);
        Assert.Equal(2, journal.Saves);
        Assert.Equal([new Counted(2), new Counted(5)], journal.Signals(id).Select(entry => entry.Signal));
        Assert.Equal([1L, 2L], journal.Signals(id).Select(entry => entry.Sequence));

        await _os.Deactivate(id);
        Assert.False(_os.IsActive(id));
        Assert.Equal(5, await probe.Total());
        Assert.Equal(2, await probe.Activations());
    }

    // Behaviour 4
    private static async Task Timers_and_reminders_fire_as_turns_on_Advance_and_a_reminder_survives_deactivation(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = _os.Get<ITurnProbe>(id);
        await probe.StartTimers();

        _os.Clock.Advance(TimeSpan.FromSeconds(1));
        await _os.Idle();
        Assert.Equal(["fired:tick"], _probe.Log);

        await _os.Deactivate(id);
        _os.Clock.Advance(TimeSpan.FromSeconds(9));
        await _os.Idle();

        Assert.Equal(["fired:tick", "deactivated:Requested", "fired:remind"], _probe.Log);
        Assert.True(_os.IsActive(id));
        Assert.Equal(2, await probe.Activations());
    }

    // Behaviour 5
    private static async Task Deactivate_runs_OnDeactivate_after_the_current_turn_and_Idle_waits_for_every_turn(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = _os.Get<ITurnProbe>(id);
        var held = probe.Hold("d");
        await _probe.Reached("d");
        var deactivated = _os.Deactivate(id);
        var idle = _os.Idle();

        await Task.Delay(Settle, TestContext.Current.CancellationToken);
        Assert.False(idle.IsCompleted);
        Assert.DoesNotContain("deactivated:Requested", _probe.Log);

        _probe.Open("d");
        await held;
        await deactivated;
        await idle;
        Assert.Equal(["start:d", "end:d", "deactivated:Requested"], _probe.Log);
        Assert.False(_os.IsActive(id));
    }

    // Behaviour 6
    private static async Task Get_of_another_brain_throws_before_activation_and_an_unregistered_type_throws_with_its_name(OS _os)
    {
        using var platform = TestStamp.Kernel();
        var other = new NeuronId(new BrainId("bob"), "turn.probe", "one");
        var probe = _os.Get<ITurnProbe>(Id("turn.probe"));

        await Assert.ThrowsAsync<ArgumentException>(() => probe.Call(other));
        Assert.False(_os.IsActive(other));

        var error = Assert.Throws<InvalidOperationException>(() => _os.Get<ITurnProbe>(Id("missing.type")));
        Assert.Contains("missing.type", error.Message, StringComparison.Ordinal);
    }

    // Ported: AOneWayCallReturnsAtOnceAndRunsBehindTheTurn
    private static async Task A_one_way_call_returns_at_once_and_runs_behind_the_turn(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.probe"));
        var held = probe.Hold("w");
        await _probe.Reached("w");

        await probe.Note("n");
        Assert.DoesNotContain("note:n", _probe.Log);

        _probe.Open("w");
        await held;
        await _os.Idle();
        Assert.Equal(["start:w", "end:w", "note:n"], _probe.Log);
    }

    private static async Task Consecutive_one_way_calls_execute_in_strict_fifo_order(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.probe"));
        for (var i = 1; i <= 20; i++)
        {
            await probe.Note($"n{i}");
        }
        await _os.Idle();

        var expected = Enumerable.Range(1, 20).Select(i => $"note:n{i}").ToArray();
        Assert.Equal(expected, _probe.Log);
    }

    private static async Task One_hundred_consecutive_one_way_calls_execute_in_strict_fifo_order(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.probe", "fifo-100"));
        for (var i = 1; i <= 100; i++)
        {
            await probe.Note($"f{i}");
        }
        await _os.Idle();

        var expected = Enumerable.Range(1, 100).Select(i => $"note:f{i}").ToArray();
        var actual = _probe.Log.Where(l => l.StartsWith("note:f", StringComparison.Ordinal)).ToArray();
        Assert.Equal(expected, actual);
    }

    private static async Task One_hundred_consecutive_one_way_calls_from_distinct_threadpool_threads_execute_in_strict_fifo_order(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.probe", "distinct-threads-100"));
        for (var i = 1; i <= 100; i++)
        {
            var tag = $"t{i}";
            await Task.Run(async () => await probe.Note(tag), TestContext.Current.CancellationToken);
        }
        await _os.Idle();

        var expected = Enumerable.Range(1, 100).Select(i => $"note:t{i}").ToArray();
        var actual = _probe.Log.Where(l => l.StartsWith("note:t", StringComparison.Ordinal)).ToArray();
        Assert.Equal(expected, actual);
    }

    private static async Task One_hundred_concurrent_one_way_tasks_execute_all_turns_without_loss(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var probe = _os.Get<ITurnProbe>(Id("turn.probe", "burst-100"));
        const int count = 100;
        using var barrier = new Barrier(count);

        var tasks = Enumerable.Range(1, count).Select(i => Task.Run(async () =>
        {
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            await probe.Note($"burst:{i}");
        }, TestContext.Current.CancellationToken)).ToArray();

        await Task.WhenAll(tasks);
        await _os.Idle();

        var loggedNotes = _probe.Log.Where(l => l.StartsWith("note:burst:", StringComparison.Ordinal)).ToList();
        Assert.Equal(count, loggedNotes.Count);
        Assert.Equal(count, loggedNotes.Distinct().Count());
    }

    // Ported: ACallCycleFailsAtTheDefaultTimeoutInsteadOfHanging
    private static async Task A_call_cycle_fails_at_the_call_timeout_on_the_TestOS_clock_instead_of_hanging(OS _os)
    {
        using var platform = TestStamp.Kernel();
        var a = Id("turn.probe", "a");
        var b = Id("turn.probe", "b");
        var cycle = _os.Get<ITurnProbe>(a).Bounce(b);

        for (var step = 0; step < 100 && !cycle.IsCompleted; step++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            _os.Clock.Advance(_os.Options.CallTimeout);
        }

        await Assert.ThrowsAsync<TimeoutException>(() => cycle);
    }

    // Ported: ADeactivationThatThrowsStillReleasesTheTurn
    private static async Task A_deactivation_that_throws_still_releases_the_turn(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        var probe = _os.Get<ITurnProbe>(id);
        await probe.Echo("up");
        _probe.ThrowOnDeactivate = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _os.Deactivate(id));
        _probe.ThrowOnDeactivate = false;

        Assert.Equal("next", await probe.Echo("next"));
        Assert.Equal(2, await probe.Activations());
    }

    // Ported: TimersTickOnAdvanceAndStop
    private static async Task A_periodic_timer_ticks_on_each_Advance_and_stops_with_the_activation(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        var id = Id("turn.probe");
        await _os.Get<ITurnProbe>(id).StartTimers();

        _os.Clock.Advance(TimeSpan.FromSeconds(5));
        await _os.Idle();
        _os.Clock.Advance(TimeSpan.FromSeconds(5));
        await _os.Idle();
        Assert.Equal(3, _probe.Log.Count(line => line is "fired:tick" or "fired:every"));

        await _os.Deactivate(id);
        _os.Clock.Advance(TimeSpan.FromSeconds(5));
        await _os.Idle();
        Assert.DoesNotContain(_probe.Log.SkipWhile(line => line != "deactivated:Requested"), line => line == "fired:every");
    }

    // Ported: DeferFacts (the deferred work runs once the turn has ended, so a call back into the neuron does not wait on it)
    private static async Task Deferred_work_runs_after_the_turn_ends(OS _os, Probe _probe)
    {
        using var platform = TestStamp.Kernel();
        await _os.Get<ITurnProbe>(Id("turn.probe")).DeferEcho("x");
        await _os.Idle();

        Assert.Equal(["turn:x", "deferred:x"], _probe.Log);
        Assert.Empty(_os.Failures);
    }
}
