using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Contracts;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Host;

internal static class Facts
{
    public static BrainId Brain() => new("e2e" + Guid.NewGuid().ToString("N")[..12]);
    public static NeuronId Id(BrainId brain, string type, string key) => new(brain, type, key);

    public static async Task Until(RunningTarget run, Func<Task<bool>> done, CancellationToken ct, int seconds = 45)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (true)
        {
            await run.Idle();
            if (await done()) { return; }
            if (limit.IsCancellationRequested) { return; }
            try { _ = await timer.WaitForNextTickAsync(limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return; }
        }
    }

    public static async Task<string[]> Heard(RunningTarget run, NeuronId listener, int count, CancellationToken ct)
    {
        await Until(run, async () => (await run.Get<IListener>(listener).Heard()).Length >= count, ct);
        await Task.Delay(300, ct);
        await run.Idle();
        return await run.Get<IListener>(listener).Heard();
    }

    public static string[] Numbers(params int[] values) => [.. values.Select(value => "n:" + value)];
}

[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Fact method names are sentences.")]
public abstract class HostConformanceFacts
{
    protected abstract IEnumerable<FrameworkTarget> Targets { get; }

    protected FrameworkTarget Target(string name)
        => Targets.SingleOrDefault(target => target.Name == name)
            ?? throw new ArgumentOutOfRangeException(nameof(name), name, "TargetNames lists a target that Targets does not yield.");

    [Theory, MemberData("TargetNames")]
    public async Task Every_target_offers_restart_deactivate_publish_fault_clock_and_checkpoint(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        var source = Facts.Id(brain, "e2e.source", "controls");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions(), ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<ISource>(source).Emit(1);
        run.FailNextPublishAfterAppend(source);
        _ = await Assert.ThrowsAnyAsync<Exception>(() => run.Get<ISource>(source).Emit(2));
        await run.Deactivate(source);
        Assert.Equal(2, await run.Get<ISource>(source).Count());
        await run.Get<ISource>(source).Emit(3);
        Assert.Equal(3, await run.Get<ISource>(source).Count());

        await run.Restart(ct);
        Assert.Equal(3, await run.Get<ISource>(source).Count());

        run.Advance(TimeSpan.FromMinutes(5));
        await run.ForceCheckpoint(brain, ct);
        Assert.Equal(3, await run.Get<ISource>(source).Count());
    }

    [Theory, MemberData("TargetNames")]
    public async Task Delivery_a_subscribed_listener_reacts_once_per_signal_in_order(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId source = Facts.Id(brain, "e2e.source", "s"), listener = Facts.Id(brain, "e2e.listener", "l");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions(), ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<IListener>(listener).Follow(source.ToString());
        for (var i = 1; i <= 5; i++) { await run.Get<ISource>(source).Emit(i); }

        Assert.Equal(Facts.Numbers(1, 2, 3, 4, 5), await Facts.Heard(run, listener, 5, ct));
    }

    [Theory, MemberData("TargetNames")]
    public async Task RestartAndCatchUp_every_signal_saved_before_a_restart_is_reacted_to_once_and_one_subscription_remains(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId source = Facts.Id(brain, "e2e.source", "s"), listener = Facts.Id(brain, "e2e.listener", "l");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions(), ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<IListener>(listener).Follow(source.ToString());
        for (var i = 1; i <= 5; i++)
        {
            await run.Get<ISource>(source).Emit(i);
            await run.Restart(ct);
        }
        await run.Get<ISource>(source).Emit(6);

        Assert.Equal(Facts.Numbers(1, 2, 3, 4, 5, 6), await Facts.Heard(run, listener, 6, ct));
        Assert.Equal(1, await run.SubscriptionCount(listener, source, typeof(Number)));
    }

    [Theory, MemberData("TargetNames")]
    public async Task StopMidReaction_a_reaction_whose_save_is_durable_never_runs_again(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId source = Facts.Id(brain, "e2e.source", "s"), listener = Facts.Id(brain, "e2e.listener", "l");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions(), ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<IListener>(listener).Follow(source.ToString());
        run.FailNextPublishAfterAppend(listener);
        await run.Get<ISource>(source).Emit(1);
        await Facts.Until(run, async () =>
        {
            await run.Deactivate(listener);
            return (await run.Get<IListener>(listener).Heard()).Length >= 1;
        }, ct);
        await run.Restart(ct);
        await run.Get<ISource>(source).Emit(2);

        Assert.Equal(Facts.Numbers(1, 2), await Facts.Heard(run, listener, 2, ct));
    }

    [Theory, MemberData("TargetNames")]
    public async Task KillBetweenWriteAndPublish_loses_nothing_after_resume(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId source = Facts.Id(brain, "e2e.source", "s"), listener = Facts.Id(brain, "e2e.listener", "l");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions(), ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<IListener>(listener).Follow(source.ToString());
        int[] killed = [2, 4, 7];
        for (var i = 1; i <= 7; i++)
        {
            if (killed.Contains(i))
            {
                run.FailNextPublishAfterAppend(source);
                _ = await Assert.ThrowsAnyAsync<Exception>(() => run.Get<ISource>(source).Emit(i));
            }
            else { await run.Get<ISource>(source).Emit(i); }
        }
        await run.Restart(ct);

        Assert.Equal(Facts.Numbers(1, 2, 3, 4, 5, 6, 7), await Facts.Heard(run, listener, 7, ct));
    }

    [Theory, MemberData("TargetNames")]
    public async Task TurnSemantics_calls_are_turns_interleaving_calls_overlap_and_a_timer_tick_is_a_turn(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId turns = Facts.Id(brain, "e2e.turns", "t"), meeting = Facts.Id(brain, "e2e.turns", "m");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions(), ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<ITurns>(turns).Arm(500);
        var busy = new[] { run.Get<ITurns>(turns).Busy(), run.Get<ITurns>(turns).Busy() };
        run.Advance(TimeSpan.FromMilliseconds(500));
        await Task.WhenAll(busy);
        await Facts.Until(run, () => Task.FromResult(Turns.Ticks(turns.ToString()) == 1), ct);
        Assert.Equal(1, Turns.Ticks(turns.ToString()));
        Assert.Equal(1, Turns.MostConcurrent(turns.ToString()));

        var met = await Task.WhenAll(run.Get<ITurns>(meeting).Meet(), run.Get<ITurns>(meeting).Meet());
        Assert.All(met, seen => Assert.Equal(2, seen));
    }

    [Theory, MemberData("TargetNames")]
    public async Task ReactivationDedupe_duplicate_references_and_reactivations_still_react_once_per_signal(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId source = Facts.Id(brain, "e2e.source", "s"), listener = Facts.Id(brain, "e2e.listener", "l");
        await using var run = await Target(target).StartHost(new FrameworkHostOptions { DuplicateDelivery = true }, ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<IListener>(listener).Follow(source.ToString());
        for (var round = 1; round <= 3; round++)
        {
            await run.Deactivate(listener);
            await run.Deactivate(source);
            await run.Get<ISource>(source).Emit(round);
            Assert.Equal(Facts.Numbers([.. Enumerable.Range(1, round)]), await Facts.Heard(run, listener, round, ct));
        }
    }

    [Theory, MemberData("TargetNames")]
    public async Task Gap_a_stale_cursor_behind_the_checkpoint_floor_gets_Gap_then_the_later_signals(string target)
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = Facts.Brain();
        NeuronId source = Facts.Id(brain, "e2e.source", "s"), listener = Facts.Id(brain, "e2e.listener", "l");
        var options = new FrameworkHostOptions { HistoryWindowSignals = 2, HistoryWindowAge = TimeSpan.FromMinutes(1), StaleCursorAfter = TimeSpan.FromMinutes(1) };
        await using var run = await Target(target).StartHost(options, ct);
        using var platform = run.Edge.EnterKernel(BrainId.Kernel);

        await run.Get<IListener>(listener).Follow(source.ToString());
        await run.Get<ISource>(source).Emit(1);
        Assert.Equal(Facts.Numbers(1), await Facts.Heard(run, listener, 1, ct));

        await run.Deactivate(listener);
        for (var i = 2; i <= 6; i++)
        {
            run.FailNextPublishAfterAppend(source);
            _ = await Assert.ThrowsAnyAsync<Exception>(() => run.Get<ISource>(source).Emit(i));
        }
        run.Advance(TimeSpan.FromMinutes(2));
        await run.ForceCheckpoint(brain, ct);

        Assert.Equal(["n:1", "gap:1-4", "n:5", "n:6"], await Facts.Heard(run, listener, 4, ct));
    }
}
