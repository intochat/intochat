using OS = DigitalBrain.Testing.TestOS;

using DigitalBrain.Contracts;

namespace DigitalBrain.Testing.Tests.Unit.Hosting;

public sealed class TurnConcurrencyFacts
{
    [Fact]
    public async Task OneWayFifoConcurrencyCallCyclesAndDeferredWork()
    {
        await TurnFacts.RunCase(A_one_way_call_returns_at_once_and_runs_behind_the_turn);
        await TurnFacts.RunCase(Consecutive_one_way_calls_execute_in_strict_fifo_order);
        await TurnFacts.RunCase(One_hundred_consecutive_one_way_calls_execute_in_strict_fifo_order);
        await TurnFacts.RunCase(One_hundred_consecutive_one_way_calls_from_distinct_threadpool_threads_execute_in_strict_fifo_order);
        await TurnFacts.RunCase(One_hundred_concurrent_one_way_tasks_execute_all_turns_without_loss);
        await TurnFacts.RunCase((os, _) => A_call_cycle_fails_at_the_call_timeout_on_the_TestOS_clock_instead_of_hanging(os));
        await TurnFacts.RunCase(A_deactivation_that_throws_still_releases_the_turn);
        await TurnFacts.RunCase(A_periodic_timer_ticks_on_each_Advance_and_stops_with_the_activation);
        await TurnFacts.RunCase(Deferred_work_runs_after_the_turn_ends);
    }

    private static async Task A_one_way_call_returns_at_once_and_runs_behind_the_turn(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(TurnFacts.Id("turn.probe"));
        var held = probe.Hold("w");
        await probeLog.Reached("w");

        await probe.Note("n");
        Assert.DoesNotContain("note:n", probeLog.Log);

        probeLog.Open("w");
        await held;
        await os.Idle();
        Assert.Equal(["start:w", "end:w", "note:n"], probeLog.Log);
    }

    private static async Task Consecutive_one_way_calls_execute_in_strict_fifo_order(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(TurnFacts.Id("turn.probe"));
        for (var i = 1; i <= 20; i++)
        {
            await probe.Note($"n{i}");
        }
        await os.Idle();

        var expected = Enumerable.Range(1, 20).Select(i => $"note:n{i}").ToArray();
        Assert.Equal(expected, probeLog.Log);
    }

    private static async Task One_hundred_consecutive_one_way_calls_execute_in_strict_fifo_order(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(TurnFacts.Id("turn.probe", "fifo-100"));
        for (var i = 1; i <= 100; i++)
        {
            await probe.Note($"f{i}");
        }
        await os.Idle();

        var expected = Enumerable.Range(1, 100).Select(i => $"note:f{i}").ToArray();
        var actual = probeLog.Log.Where(l => l.StartsWith("note:f", StringComparison.Ordinal)).ToArray();
        Assert.Equal(expected, actual);
    }

    private static async Task One_hundred_consecutive_one_way_calls_from_distinct_threadpool_threads_execute_in_strict_fifo_order(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(TurnFacts.Id("turn.probe", "distinct-threads-100"));
        for (var i = 1; i <= 100; i++)
        {
            var tag = $"t{i}";
            await Task.Run(async () => await probe.Note(tag), TestContext.Current.CancellationToken);
        }
        await os.Idle();

        var expected = Enumerable.Range(1, 100).Select(i => $"note:t{i}").ToArray();
        var actual = probeLog.Log.Where(l => l.StartsWith("note:t", StringComparison.Ordinal)).ToArray();
        Assert.Equal(expected, actual);
    }

    private static async Task One_hundred_concurrent_one_way_tasks_execute_all_turns_without_loss(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var probe = os.Get<ITurnProbe>(TurnFacts.Id("turn.probe", "burst-100"));
        const int count = 100;
        using var barrier = new Barrier(count);

        var tasks = Enumerable.Range(1, count).Select(i => Task.Run(async () =>
        {
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            await probe.Note($"burst:{i}");
        }, TestContext.Current.CancellationToken)).ToArray();

        await Task.WhenAll(tasks);
        await os.Idle();

        var loggedNotes = probeLog.Log.Where(l => l.StartsWith("note:burst:", StringComparison.Ordinal)).ToList();
        Assert.Equal(count, loggedNotes.Count);
        Assert.Equal(count, loggedNotes.Distinct().Count());
    }

    private static async Task A_call_cycle_fails_at_the_call_timeout_on_the_TestOS_clock_instead_of_hanging(OS os)
    {
        using var platform = TestStamp.Kernel();
        var a = TurnFacts.Id("turn.probe", "a");
        var b = TurnFacts.Id("turn.probe", "b");
        var cycle = os.Get<ITurnProbe>(a).Bounce(b);

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
        for (var step = 0; step < 500 && !cycle.IsCompleted && await timer.WaitForNextTickAsync(TestContext.Current.CancellationToken); step++)
        {
            os.Clock.Advance(os.Options.CallTimeout);
        }

        await Assert.ThrowsAsync<TimeoutException>(() => cycle);
    }

    private static async Task A_deactivation_that_throws_still_releases_the_turn(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var id = TurnFacts.Id("turn.probe");
        var probe = os.Get<ITurnProbe>(id);
        await probe.Echo("up");
        probeLog.ThrowOnDeactivate = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => os.Deactivate(id));
        probeLog.ThrowOnDeactivate = false;

        Assert.Equal("next", await probe.Echo("next"));
        Assert.Equal(2, await probe.Activations());
    }

    private static async Task A_periodic_timer_ticks_on_each_Advance_and_stops_with_the_activation(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        var id = TurnFacts.Id("turn.probe");
        await os.Get<ITurnProbe>(id).StartTimers();

        os.Clock.Advance(TimeSpan.FromSeconds(5));
        await os.Idle();
        os.Clock.Advance(TimeSpan.FromSeconds(5));
        await os.Idle();
        Assert.Equal(3, probeLog.Log.Count(line => line is "fired:tick" or "fired:every"));

        await os.Deactivate(id);
        os.Clock.Advance(TimeSpan.FromSeconds(5));
        await os.Idle();
        Assert.DoesNotContain(probeLog.Log.SkipWhile(line => line != "deactivated:Requested"), line => line == "fired:every");
    }

    private static async Task Deferred_work_runs_after_the_turn_ends(OS os, Probe probeLog)
    {
        using var platform = TestStamp.Kernel();
        await os.Get<ITurnProbe>(TurnFacts.Id("turn.probe")).DeferEcho("x");
        await os.Idle();

        Assert.Equal(["turn:x", "deferred:x"], probeLog.Log);
        Assert.Empty(os.Failures);
    }
}
