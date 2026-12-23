using IntoChat.Tests;
using IntoChat.Testing;
using IntoChat.Modules.Time.Reminders;
using IntoChat.Modules.Time.Reminders.Signals;
using IntoChat.Modules.Time.Timers.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ITimer = IntoChat.Modules.Time.Timers.ITimer;

namespace IntoChat.Modules.Time.Tests;

// The plain Time neurons (06-03), one fact body per behaviour. The Unit tier runs each on TestOS (a controlled clock); the
// Integration tier compiles this same file and runs each on TestOS and on SiloHost.Local (FakeTimeProvider virtual clock,
// the runtime BrainLog), so the same fact holds on both runtimes (R4-05).
public sealed class TimeNeuronFacts(TimeFixture fixture) : IClassFixture<TimeFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);

    public static TheoryData<NeuronRuntimeKind> Kinds => TimeFixture.Kinds;

    [Theory, MemberData(nameof(Kinds))]
    public async Task TimersFireOneShotPeriodicReplaceScheduleAndRejectInvalidInputs(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var fakeTime = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var ownedSilo = kind == NeuronRuntimeKind.Silo
            ? await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: s => s.AddSingleton<TimeProvider>(fakeTime))
            : null;
        var runtime = ownedSilo ?? await fixture.Runtime(kind);
        using var person = runtime.As(Who.Person);

        var onceId = runtime.Id("timer", "once");
        var once = runtime.Get<ITimer>(onceId);
        await once.Start(TimeSpan.FromMilliseconds(100));
        var tick = Assert.Single(await runtime.WaitForSignals<TimerTick>(onceId, 1, Within, ct));
        Assert.Equal($"{onceId.Brain.Value}/once", tick.TimerId);
        await runtime.Elapse(TimeSpan.FromMilliseconds(300), ct);
        Assert.Single(await runtime.Signals<TimerTick>(onceId, ct));
        await once.Stop();
        await once.Stop();

        var periodicId = runtime.Id("timer", "periodic");
        var periodic = runtime.Get<ITimer>(periodicId);
        await periodic.Start(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(80));
        await runtime.WaitForSignals<TimerTick>(periodicId, 3, Within, ct);
        await periodic.Stop();
        var stopped = (await runtime.Signals<TimerTick>(periodicId, ct)).Count;
        await runtime.Elapse(TimeSpan.FromMilliseconds(300), ct);
        Assert.Equal(stopped, (await runtime.Signals<TimerTick>(periodicId, ct)).Count);

        var replacedId = runtime.Id("timer", "replaced");
        var replaced = runtime.Get<ITimer>(replacedId);
        await replaced.Start(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300));
        await replaced.Start(TimeSpan.FromMilliseconds(100));
        await runtime.WaitForSignals<TimerTick>(replacedId, 1, Within, ct);
        await runtime.Elapse(TimeSpan.FromMilliseconds(500), ct);
        Assert.Single(await runtime.Signals<TimerTick>(replacedId, ct));

        var invalidId = runtime.Id("timer", "invalid");
        var invalid = runtime.Get<ITimer>(invalidId);
        await invalid.Start(TimeSpan.FromMilliseconds(150));
        foreach (var due in new[] { TimeSpan.FromTicks(-1), Timeout.InfiniteTimeSpan, TimeSpan.MaxValue })
        { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => invalid.Start(due)); }
        foreach (var period in new[] { TimeSpan.Zero, TimeSpan.FromTicks(-1), TimeSpan.MaxValue })
        { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => invalid.Start(TimeSpan.Zero, period)); }
        Assert.Equal($"{invalidId.Brain.Value}/invalid", Assert.Single(await runtime.WaitForSignals<TimerTick>(invalidId, 1, Within, ct)).TimerId);
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task RemindersPublishTypedTicksStopIdempotentlyAndRejectInvalidSchedules(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var fakeTime = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var ownedSilo = kind == NeuronRuntimeKind.Silo
            ? await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: s => s.AddSingleton<TimeProvider>(fakeTime))
            : null;
        var runtime = ownedSilo ?? await fixture.Runtime(kind);
        using var person = runtime.As(Who.Person);

        var id = runtime.Id("reminder", "live");
        var reminder = runtime.Get<IReminder>(id);
        await reminder.Start(TimeSpan.Zero, TimeSpan.FromMilliseconds(150));
        var ticks = await runtime.WaitForSignals<ReminderTick>(id, 2, Within, ct);
        await reminder.Stop();
        await reminder.Stop();
        Assert.All(ticks, tick => Assert.Equal(id, tick.ReminderId));

        var invalid = runtime.Get<IReminder>(runtime.Id("reminder", "invalid"));
        foreach (var due in new[] { TimeSpan.FromTicks(-1), Timeout.InfiniteTimeSpan, TimeSpan.MaxValue })
        { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => invalid.Start(due, TimeSpan.FromMinutes(1))); }
        foreach (var period in new[] { TimeSpan.Zero, Timeout.InfiniteTimeSpan, TimeSpan.MaxValue })
        { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => invalid.Start(TimeSpan.Zero, period)); }
    }

    // A reminder is durable across restart while an in-memory timer loses its schedule on restart.
    [Fact]
    public async Task AReminderSurvivesARestartWhileATimerLosesItsSchedule()
    {
        var ct = TestContext.Current.CancellationToken;
        var fakeTime = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var runtime = await fixture.Start(
            NeuronRuntimeKind.Silo,
            ct,
            siloServices: services => services.AddSingleton<TimeProvider>(fakeTime));
        using var person = runtime.As(Who.Person);
        var id = runtime.Id("reminder", "durable");
        var timerId = runtime.Id("timer", "restarted");
        await runtime.Get<ITimer>(timerId).Start(TimeSpan.FromSeconds(30));
        await runtime.Get<IReminder>(id).Start(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));
        var before = (await runtime.WaitForSignals<ReminderTick>(id, 1, Within, ct)).Count;

        await runtime.Restart(ct);

        // Advance FakeTimeProvider in bounded 5s steps past the 30s in-memory timer deadline as the restarted silo
        // loads its durable reminder table — zero wall-clock waiting, proves the in-memory timer was lost on restart
        // while the durable Orleans reminder fires on the restarted silo!
        var advanced = TimeSpan.Zero;
        await AsyncWait.EventuallyAsync(async () =>
        {
            fakeTime.Advance(TimeSpan.FromSeconds(5));
            advanced += TimeSpan.FromSeconds(5);
            return advanced >= TimeSpan.FromSeconds(35) && (await runtime.Signals<ReminderTick>(id, ct)).Count > before;
        }, timeout: Within, ct: ct);
        Assert.Empty(await runtime.Signals<TimerTick>(timerId, ct));
        await runtime.Get<IReminder>(id).Stop();
    }
}
