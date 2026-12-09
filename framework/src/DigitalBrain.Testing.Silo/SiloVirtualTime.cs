using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Testing;

/// <summary>
/// Wires a virtual <see cref="TimeProvider"/> (such as <see cref="TestClock"/> or <c>FakeTimeProvider</c>) into an Orleans 10+ silo
/// for grain timers (<c>Orleans.Runtime.TimeProviderNames.Grains</c>) and reminders (<c>Orleans.Reminders.ReminderTimeProviderNames.Reminders</c>)
/// while keeping the unkeyed <see cref="TimeProvider"/> and Orleans' internal transport, membership, directory, and lifecycle pumps pinned to
/// <see cref="TimeProvider.System"/> so ASP.NET Core / Polly / Orleans internal timeouts never freeze when virtual time is paused.
/// </summary>
public static class SiloVirtualTime
{
    public const string VirtualNeuronClockKey = "DigitalBrain.VirtualNeuronClock";

    private static readonly string[] SystemKeys =
    [
        Orleans.Runtime.TimeProviderNames.Messaging,
        Orleans.Runtime.TimeProviderNames.SystemTimers,
        Orleans.Runtime.TimeProviderNames.Membership,
        Orleans.Runtime.TimeProviderNames.ActivationManagement,
        Orleans.Runtime.TimeProviderNames.GrainDirectory,
    ];

    public static IServiceCollection UseVirtualGrainTime(this IServiceCollection services, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(clock);

        var siloClock = new ThreadPoolDispatchedClock(clock);

        foreach (var systemKey in SystemKeys)
        {
            services.RemoveAllKeyed<TimeProvider>(systemKey);
            services.AddKeyedSingleton<TimeProvider>(systemKey, TimeProvider.System);
        }

        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(TimeProvider.System);

        services.RemoveAllKeyed<TimeProvider>(VirtualNeuronClockKey);
        services.AddKeyedSingleton<TimeProvider>(VirtualNeuronClockKey, clock);
        services.RemoveAllKeyed<TimeProvider>(Orleans.Runtime.TimeProviderNames.Grains);
        services.AddKeyedSingleton<TimeProvider>(Orleans.Runtime.TimeProviderNames.Grains, siloClock);
        services.RemoveAllKeyed<TimeProvider>(Orleans.Reminders.ReminderTimeProviderNames.Reminders);
        services.AddKeyedSingleton<TimeProvider>(Orleans.Reminders.ReminderTimeProviderNames.Reminders, siloClock);
        return services;
    }

    // Dispatches TimerCallback onto the ThreadPool (matching System.Threading.Timer semantics) so Orleans'
    // LocalReminderService and GrainTimer AsyncTimer.NextTick never hijack the caller's thread when TestClock.Advance() fires.
    private sealed class ThreadPoolDispatchedClock(TimeProvider inner) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return inner.CreateTimer(
                static pair => ThreadPool.UnsafeQueueUserWorkItem(
                    static p =>
                    {
                        var (cb, st) = ((TimerCallback, object?))p!;
                        cb(st);
                    },
                    pair),
                (callback, state),
                dueTime,
                period);
        }
    }
}
