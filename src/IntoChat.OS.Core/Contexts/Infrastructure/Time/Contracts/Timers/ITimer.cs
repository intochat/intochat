using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Time.Timers;

[NeuronAlias("timer")]
[DefaultNeuronType("timer")]
[DigitalBrain.Brains.RequiresCapability(DigitalBrain.Brains.BrainCapability.BackgroundAutomation)]
public interface ITimer
{
    // Replace the activation-local schedule. Null period means one shot.
    Task Start(TimeSpan dueTime, TimeSpan? period = null);
    // Stop scheduling. Already published signals are not recalled.
    Task Stop();
}
