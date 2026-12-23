using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Time.Reminders
{
    [NeuronAlias("reminder"), DefaultNeuronType("reminder")]
    public interface IReminder
    {
        Task Start(TimeSpan dueTime, TimeSpan period);
        Task Stop();
    }
}

namespace IntoChat.Modules.Time.Reminders.Signals
{
    [Signal("time.reminder-tick")]
    public sealed record ReminderTick(
        NeuronId ReminderId,
        DateTimeOffset ObservedAt) : Signal;
}

namespace IntoChat.Modules.Time.Timers
{
    [NeuronAlias("timer"), DefaultNeuronType("timer")]
    public interface ITimer
    {
        Task Start(TimeSpan dueTime, TimeSpan? period = null);
        Task Stop();
    }
}

namespace IntoChat.Modules.Time.Timers.Signals
{
    [Signal("time.timer-tick")]
    public sealed record TimerTick(
        string TimerId,
        DateTimeOffset ObservedAt) : Signal;
}
