using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Time.Reminders
{
    [NeuronAlias("reminder"), DefaultNeuronType("reminder"), RequiresCapability(BrainCapability.BackgroundAutomation)]
    public interface IReminder
    {
        Task Start(TimeSpan dueTime, TimeSpan period);
        Task Stop();
    }
}

namespace IntoChat.OS.Modules.Time.Reminders.Signals
{
    [Signal("time.reminder-tick")]
    public sealed record ReminderTick(
        NeuronId ReminderId,
        DateTimeOffset ObservedAt) : Signal;
}

namespace IntoChat.OS.Modules.Time.Timers
{
    [NeuronAlias("timer"), DefaultNeuronType("timer"), RequiresCapability(BrainCapability.BackgroundAutomation)]
    public interface ITimer
    {
        Task Start(TimeSpan dueTime, TimeSpan? period = null);
        Task Stop();
    }
}

namespace IntoChat.OS.Modules.Time.Timers.Signals
{
    [Signal("time.timer-tick")]
    public sealed record TimerTick(
        string TimerId,
        DateTimeOffset ObservedAt) : Signal;
}
