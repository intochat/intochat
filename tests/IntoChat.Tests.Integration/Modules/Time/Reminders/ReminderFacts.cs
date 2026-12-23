using IntoChat.Tests;
using IntoChat.Testing;
using IntoChat.Modules.Time.Reminders;
using IntoChat.Modules.Time.Reminders.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using DB = DigitalBrain;

namespace IntoChat.Modules.Time.Tests.Integration;

// The plain ReminderNeuron against the silo's reminder provider (06-03): registrations are the runtime host grain's
// (neuron.host/{brain}/reminder/{key}), so provider faults, retries and queued deliveries are observed on that grain id.
[Trait("host", "own")]
public sealed class ReminderFacts(TimeFixture fixture)
{
    private static GrainId HostOf(DB.NeuronId id) => GrainId.Create("host.neuron-reminder", id.ToString());

    private static Task Remind(IServiceProvider services, GrainId host, string reminder, CancellationToken ct)
        => services.GetRequiredService<IGrainFactory>().GetGrain<IRemindable>(host).ReceiveReminder(reminder, default, ct);

    private static Task CollectIdleActivations(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<IGrainFactory>().GetGrain<IManagementGrain>(0).ForceActivationCollection(TimeSpan.Zero, ct);

    private async Task<(INeuronRuntime Runtime, IReminder Reminder, GrainId Host)> Start(string key, ReminderControl control, CancellationToken ct)
    {
        var runtime = await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: services => services.UseReminderControl(control));
        var id = runtime.Id("reminder", key);
        return (runtime, runtime.Get<IReminder>(id), HostOf(id));
    }

    [Fact]
    public async Task RegistrationUpdatesInPlaceValidatesBeforeMutationAndStopsIdempotently()
    {
        var ct = TestContext.Current.CancellationToken;
        var control = new ReminderControl();
        var (runtime, reminder, host) = await Start("registration", control, ct);
        await using var _ = runtime;
        using var person = runtime.As(Who.Person);
        await reminder.Start(TimeSpan.FromDays(1), TimeSpan.FromMinutes(1));
        var initial = Assert.Single((await control.Table.ReadRows(host, ct)).Reminders);
        foreach (var due in new[] { TimeSpan.FromTicks(-1), Timeout.InfiniteTimeSpan, TimeSpan.MaxValue })
        { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reminder.Start(due, TimeSpan.FromMinutes(1))); }
        // Under the host's minimum period (100 ms here) the provider refuses before writing.
        foreach (var period in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(99), Timeout.InfiniteTimeSpan })
        { await Assert.ThrowsAnyAsync<ArgumentException>(() => reminder.Start(TimeSpan.Zero, period)); }
        Assert.Equal(initial.ETag, Assert.Single((await control.Table.ReadRows(host, ct)).Reminders).ETag);
        await reminder.Start(TimeSpan.FromDays(2), TimeSpan.FromMinutes(2));
        var updated = Assert.Single((await control.Table.ReadRows(host, ct)).Reminders);
        Assert.Equal(initial.ReminderName, updated.ReminderName);
        Assert.Equal(TimeSpan.FromMinutes(2), updated.Period);
        await reminder.Stop();
        await reminder.Stop();
        Assert.Empty((await control.Table.ReadRows(host, ct)).Reminders);
    }

    [Fact]
    public async Task ProviderFailuresReachCallerAndAllowRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var control = new ReminderControl { FailRegister = true };
        var (runtime, reminder, host) = await Start("failures", control, ct);
        await using var _ = runtime;
        using var person = runtime.As(Who.Person);
        var initialEx = await Assert.ThrowsAsync<InvalidOperationException>(() => reminder.Start(TimeSpan.FromDays(1), TimeSpan.FromMinutes(1)));
        Assert.Contains("IOException", initialEx.Message, StringComparison.Ordinal);
        Assert.Empty((await control.Table.ReadRows(host, ct)).Reminders);
        await reminder.Start(TimeSpan.FromDays(1), TimeSpan.FromMinutes(1));
        control.FailUnregister = true;
        var committed = Assert.Single((await control.Table.ReadRows(host, ct)).Reminders).ETag;
        control.FailRegister = true;
        var registerEx = await Assert.ThrowsAsync<InvalidOperationException>(() => reminder.Start(TimeSpan.Zero, TimeSpan.FromMinutes(2)));
        Assert.Contains("IOException", registerEx.Message, StringComparison.Ordinal);
        Assert.Equal(committed, Assert.Single((await control.Table.ReadRows(host, ct)).Reminders).ETag);
        var stopEx = await Assert.ThrowsAsync<InvalidOperationException>(reminder.Stop);
        Assert.Contains("IOException", stopEx.Message, StringComparison.Ordinal);
        Assert.Single((await control.Table.ReadRows(host, ct)).Reminders);
        await reminder.Stop();
        Assert.Empty((await control.Table.ReadRows(host, ct)).Reminders);
    }

    [Fact]
    public async Task LostAcknowledgementsAndFailedLookupCanBeRetriedWithoutDuplicateRegistrations()
    {
        var ct = TestContext.Current.CancellationToken;
        var control = new ReminderControl { FailAfterRegister = true };
        var (runtime, reminder, host) = await Start("ambiguous", control, ct);
        await using var _ = runtime;
        using var person = runtime.As(Who.Person);
        var ambigRegisterEx = await Assert.ThrowsAsync<InvalidOperationException>(() => reminder.Start(TimeSpan.FromDays(1), TimeSpan.FromMinutes(1)));
        Assert.Contains("IOException", ambigRegisterEx.Message, StringComparison.Ordinal);
        Assert.Single((await control.Table.ReadRows(host, ct)).Reminders);
        await reminder.Start(TimeSpan.FromDays(1), TimeSpan.FromMinutes(2));
        Assert.Equal(TimeSpan.FromMinutes(2), Assert.Single((await control.Table.ReadRows(host, ct)).Reminders).Period);
        control.FailRead = true;
        var ambigStopReadEx = await Assert.ThrowsAsync<InvalidOperationException>(reminder.Stop);
        Assert.Contains("IOException", ambigStopReadEx.Message, StringComparison.Ordinal);
        Assert.Single((await control.Table.ReadRows(host, ct)).Reminders);
        control.FailAfterUnregister = true;
        var ambigStopAfterEx = await Assert.ThrowsAsync<InvalidOperationException>(reminder.Stop);
        Assert.Contains("IOException", ambigStopAfterEx.Message, StringComparison.Ordinal);
        Assert.Empty((await control.Table.ReadRows(host, ct)).Reminders);
        await reminder.Stop();
    }

    [Fact]
    public async Task QueuedTicksAreAllowedAfterStopAndUnknownNamesAreIgnored()
    {
        var ct = TestContext.Current.CancellationToken;
        var control = new ReminderControl();
        var (runtime, reminder, host) = await Start("queued", control, ct);
        await using var _ = runtime;
        using var person = runtime.As(Who.Person);
        var id = runtime.Id("reminder", "queued");
        await reminder.Start(TimeSpan.FromDays(1), TimeSpan.FromMinutes(1));
        await reminder.Stop();
        // Inject already-queued deliveries through Orleans, without invoking the neuron directly.
        await Remind(runtime.Services, host, "unrelated", ct);
        await Remind(runtime.Services, host, "tick", ct);
        Assert.Equal(id, Assert.Single(await runtime.Signals<ReminderTick>(id, ct)).ReminderId);
        await Remind(runtime.Services, host, "tick", ct);
        Assert.Equal(2, (await runtime.Signals<ReminderTick>(id, ct)).Count);
        Assert.Empty((await control.Table.ReadRows(host, ct)).Reminders);
    }

    [Fact]
    public async Task ReminderReactivatesItsNeuronAfterTheActivationIsCollected()
    {
        var ct = TestContext.Current.CancellationToken;
        var control = new ReminderControl();
        var fakeTime = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        var runtime = await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: services =>
        {
            services.UseReminderControl(control);
            services.AddSingleton<TimeProvider>(fakeTime);
        });
        await using var _ = runtime;
        var id = runtime.Id("reminder", "reactivate");
        var reminder = runtime.Get<IReminder>(id);
        var host = HostOf(id);
        using var person = runtime.As(Who.Person);
        await reminder.Start(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        await AsyncWait.EventuallyAsync(() =>
        {
            fakeTime.Advance(TimeSpan.FromSeconds(1));
            return control.Delivered.Reader.Count > 0;
        }, timeout: TimeSpan.FromSeconds(10), ct: ct);
        var before = await control.NextDeliveryAsync(ct);

        await runtime.Deactivate(id, ct);
        await CollectIdleActivations(runtime.Services, ct);
        await AsyncWait.EventuallyAsync(() =>
        {
            fakeTime.Advance(TimeSpan.FromSeconds(5));
            while (control.Delivered.Reader.TryRead(out var after))
            {
                if (after.Id == host && !ReferenceEquals(before.Activation, after.Activation))
                {
                    return true;
                }
            }
            return false;
        }, timeout: TimeSpan.FromSeconds(15), ct: ct);

        await reminder.Stop();
    }
}
