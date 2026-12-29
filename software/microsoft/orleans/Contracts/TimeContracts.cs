using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace Microsoft.Software.Orleans.Contracts
{
    [NeuronAlias("reminder"), DefaultNeuronType("reminder")]
    public interface IReminder : IGrainWithStringKey
    {
        Task Start(TimeSpan dueTime, TimeSpan period);
        Task Stop();
    }
}

namespace Microsoft.Software.Orleans.Contracts
{
    [Signal("time.reminder-tick")]
    public sealed record ReminderTick(
        NeuronId ReminderId,
        DateTimeOffset ObservedAt) : Signal;
}

namespace Microsoft.Software.Orleans.Contracts
{
    [NeuronAlias("timer"), DefaultNeuronType("timer")]
    public interface ITimer : IGrainWithStringKey
    {
        Task Start(TimeSpan dueTime, TimeSpan? period = null);
        Task Stop();
    }
}

namespace Microsoft.Software.Orleans.Contracts
{
    [Signal("time.timer-tick")]
    public sealed record TimerTick(
        string TimerId,
        DateTimeOffset ObservedAt) : Signal;
}
