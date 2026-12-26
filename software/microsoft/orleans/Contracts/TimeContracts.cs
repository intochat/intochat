using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using Orleans;

namespace IntoChat.Time.Reminders
{
    [NeuronAlias("reminder"), DefaultNeuronType("reminder")]
    public interface IReminder : IGrainWithStringKey
    {
        Task Start(TimeSpan dueTime, TimeSpan period);
        Task Stop();
    }
}

namespace IntoChat.Time.Reminders.Signals
{
    [Signal("time.reminder-tick")]
    public sealed record ReminderTick(
        NeuronId ReminderId,
        DateTimeOffset ObservedAt) : Signal;
}

namespace IntoChat.Time.Timers
{
    [NeuronAlias("timer"), DefaultNeuronType("timer")]
    public interface ITimer : IGrainWithStringKey
    {
        Task Start(TimeSpan dueTime, TimeSpan? period = null);
        Task Stop();
    }
}

namespace IntoChat.Time.Timers.Signals
{
    [Signal("time.timer-tick")]
    public sealed record TimerTick(
        string TimerId,
        DateTimeOffset ObservedAt) : Signal;
}
