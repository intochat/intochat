using DigitalBrain.Time;

namespace DigitalBrain.Scheduling;

public sealed record TimeState(IReadOnlyList<ScheduleRegistration> Registrations)
{
    public TimeState() : this([]) { }
}
