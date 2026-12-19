using DigitalBrain.Neurons;
using DigitalBrain.Time;

namespace DigitalBrain.Scheduling;

[Neuron("time")]
public sealed class TimeNeuron : Neuron<TimeState>, ITime
{
    public async Task Register(string owner, string schedule, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(owner);
        Schedule parsed;
        try { parsed = Schedule.Parse(schedule); }
        catch (FormatException error) { throw new ArgumentException(error.Message, nameof(schedule), error); }

        if (State.Registrations.Any(r => r.Owner == owner && r.Schedule == schedule)) { return; }
        await Save(new TimeState([.. State.Registrations, new ScheduleRegistration(owner, schedule)]), [new Registered(owner, schedule)]).ConfigureAwait(true);
        await Start(parsed).ConfigureAwait(true);
    }

    public async Task Unregister(string owner, CancellationToken ct)
    {
        var removed = State.Registrations.Where(r => r.Owner == owner).ToList();
        if (removed.Count == 0) { return; }
        var kept = State.Registrations.Where(r => r.Owner != owner).ToList();
        await Save(new TimeState(kept), [.. removed.Select(r => new Unregistered(r.Owner, r.Schedule))]).ConfigureAwait(true);
        foreach (var text in removed.Select(r => r.Schedule).Distinct().Where(text => kept.All(r => r.Schedule != text)))
        {
            await Context.Reminders.Stop(text).ConfigureAwait(true);
        }
    }

    public Task<IReadOnlyList<ScheduleRegistration>> Registered(CancellationToken ct) => Task.FromResult(State.Registrations);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        foreach (var text in State.Registrations.Select(r => r.Schedule).Distinct())
        {
            await Start(Schedule.Parse(text)).ConfigureAwait(true);
        }
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (State.Registrations.Any(r => r.Schedule == name))
        {
            var now = Context.Time.GetUtcNow();
            await Publish(new Tick(name, now)).ConfigureAwait(true);
            try
            {
                var schedule = Schedule.Parse(name);
                var dueTime = schedule.NextAfter(now) - now;
                await Context.Reminders.Start(schedule.Text, dueTime, schedule.Period).ConfigureAwait(true);
            }
            catch (FormatException error) { _ = error; }
        }
    }

    private Task Start(Schedule schedule)
    {
        var now = Context.Time.GetUtcNow();
        return Context.Reminders.Start(schedule.Text, schedule.NextAfter(now) - now, schedule.Period);
    }
}
