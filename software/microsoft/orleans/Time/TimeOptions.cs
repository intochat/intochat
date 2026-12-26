using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
namespace Microsoft.Software.Orleans.Time;

public sealed class TimeModuleOptions
{
    public TimeSpan? MinimumReminderPeriod { get; set; }

    public TimeSpan? MinimumTimerPeriod { get; set; }

    public bool PauseTimers { get; set; }
}
