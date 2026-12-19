using DigitalBrain.Time;

namespace DigitalBrain.Kernel;

internal readonly record struct ScheduleDelta(
    IReadOnlySet<string> Unchanged,
    IReadOnlySet<string> Added,
    IReadOnlySet<string> Removed)
{
    public bool HasChanges => Added.Count > 0 || Removed.Count > 0;
}

internal static class ScheduleDiff
{
    public static ScheduleDelta Diff(IEnumerable<string> heldSchedules, IEnumerable<string> wantedSchedules)
    {
        ArgumentNullException.ThrowIfNull(heldSchedules);
        ArgumentNullException.ThrowIfNull(wantedSchedules);

        var held = heldSchedules.ToHashSet(StringComparer.Ordinal);
        var wanted = wantedSchedules.ToHashSet(StringComparer.Ordinal);

        var unchanged = held.Intersect(wanted).ToHashSet(StringComparer.Ordinal);
        var added = wanted.Except(held).ToHashSet(StringComparer.Ordinal);
        var removed = held.Except(wanted).ToHashSet(StringComparer.Ordinal);

        return new ScheduleDelta(unchanged, added, removed);
    }

    public static bool NeedsUpdate(IEnumerable<string> heldSchedules, IEnumerable<string> wantedSchedules)
    {
        ArgumentNullException.ThrowIfNull(heldSchedules);
        ArgumentNullException.ThrowIfNull(wantedSchedules);

        var held = heldSchedules.ToHashSet(StringComparer.Ordinal);
        var wanted = wantedSchedules.ToHashSet(StringComparer.Ordinal);
        return !held.SetEquals(wanted);
    }

    public static async Task Apply(ITime time, string owner, IReadOnlyList<Schedule> schedules, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(schedules);

        var held = (await time.Registered(ct).ConfigureAwait(true))
            .Where(r => r.Owner == owner)
            .Select(r => r.Schedule)
            .ToHashSet(StringComparer.Ordinal);

        var wanted = schedules.Select(s => s.Text).ToHashSet(StringComparer.Ordinal);
        if (held.SetEquals(wanted)) { return; }

        if (held.Count > 0)
        {
            await time.Unregister(owner, ct).ConfigureAwait(true);
        }

        foreach (var text in wanted)
        {
            await time.Register(owner, text, ct).ConfigureAwait(true);
        }
    }
}
