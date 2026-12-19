using DigitalBrain.Contracts;

namespace DigitalBrain.Time;

public sealed record ScheduleRegistration(string Owner, string Schedule);

[NeuronAlias("time"), DefaultNeuronType("time"), DefaultNeuronKey("default")]
public interface ITime
{
    Task Register(string owner, string schedule, CancellationToken ct);

    Task Unregister(string owner, CancellationToken ct);

    [ReadOnlyCall]
    Task<IReadOnlyList<ScheduleRegistration>> Registered(CancellationToken ct);
}
