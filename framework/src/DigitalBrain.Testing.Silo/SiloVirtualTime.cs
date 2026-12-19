using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Testing;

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
            _ = services.RemoveAllKeyed<TimeProvider>(systemKey);
            _ = services.AddKeyedSingleton<TimeProvider>(systemKey, TimeProvider.System);
        }

        _ = services.RemoveAll<TimeProvider>();
        _ = services.AddSingleton<TimeProvider>(TimeProvider.System);
        _ = services.RemoveAllKeyed<TimeProvider>(VirtualNeuronClockKey);
        _ = services.AddKeyedSingleton<TimeProvider>(VirtualNeuronClockKey, clock);
        _ = services.RemoveAllKeyed<TimeProvider>(Orleans.Runtime.TimeProviderNames.Grains);
        _ = services.AddKeyedSingleton<TimeProvider>(Orleans.Runtime.TimeProviderNames.Grains, siloClock);
        _ = services.RemoveAllKeyed<TimeProvider>(Orleans.Reminders.ReminderTimeProviderNames.Reminders);
        _ = services.AddKeyedSingleton<TimeProvider>(Orleans.Reminders.ReminderTimeProviderNames.Reminders, siloClock);
        return services;
    }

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
