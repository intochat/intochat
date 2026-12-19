using Azure;

namespace IntoChat.OS.Modules.Microsoft.Azure;

internal sealed record AppRevision(string Name, bool Active, int Replicas);

internal abstract class AppRevisions
{
    public abstract Task<IReadOnlyList<AppRevision>> List(CancellationToken ct);

    public abstract Task<(string? Latest, string? LatestReady)> Heads(CancellationToken ct);

    public abstract Task Deactivate(string name, CancellationToken ct);

    public abstract Task Activate(string name, CancellationToken ct);

    public abstract Task EnsureMultipleMode(CancellationToken ct);

    public abstract Task SetTrafficToLatest(CancellationToken ct);

    public abstract Task SetTrafficToRevision(string revisionName, CancellationToken ct);
}

internal static class RevisionHandover
{
    private const int RollbackDrainMaxPolls = 12;

    public static async Task<T> StopThenUpdate<T>(
        AppRevisions revisions,
        Func<Task<T>> update,
        int drainPolls,
        int readyPolls,
        Func<CancellationToken, Task> pause,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(pause);

        var (stopped, result) = await StopRevisionsAndRunUpdateAsync(revisions, update, drainPolls, pause, ct);
        await EnsureActive(revisions, ct);
        var latest = await WaitForLatestReadyOrRestoreAsync(revisions, stopped, drainPolls, readyPolls, pause, ct);
        await CompleteHandoverTrafficAsync(revisions, latest, ct);
        return result;
    }

    public static async Task EnsureActive(AppRevisions revisions, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        if ((await revisions.List(ct)).Any(static revision => revision.Active))
        {
            return;
        }

        if ((await revisions.Heads(ct)).Latest is { Length: > 0 } latest)
        {
            await revisions.Activate(latest, ct);
        }
    }

    private static async Task<(List<string> Stopped, T Result)> StopRevisionsAndRunUpdateAsync<T>(
        AppRevisions revisions,
        Func<Task<T>> update,
        int drainPolls,
        Func<CancellationToken, Task> pause,
        CancellationToken ct)
    {
        var stopped = new List<string>();
        try
        {
            await DeactivateActiveRevisionsAsync(revisions, stopped, ct);
            for (var poll = 0; poll < drainPolls && (await revisions.List(ct)).Any(static r => r.Replicas > 0); poll++)
            {
                await pause(ct);
            }

            return (stopped, await update());
        }
        catch (Exception original)
        {
            await Restore(revisions, stopped, failed: null, original, drainPolls, pause);
            throw;
        }
    }

    private static async Task DeactivateActiveRevisionsAsync(
        AppRevisions revisions,
        List<string> stopped,
        CancellationToken ct)
    {
        await revisions.EnsureMultipleMode(ct);
        foreach (var revision in await revisions.List(ct))
        {
            if (revision.Active)
            {
                stopped.Add(revision.Name);
                await revisions.Deactivate(revision.Name, ct);
            }
        }
    }

    private static async Task<string?> WaitForLatestReadyOrRestoreAsync(
        AppRevisions revisions,
        List<string> stopped,
        int drainPolls,
        int readyPolls,
        Func<CancellationToken, Task> pause,
        CancellationToken ct)
    {
        var (latest, _) = await revisions.Heads(ct);
        for (var poll = 0; poll < readyPolls && !await Ready(revisions, latest, ct); poll++)
        {
            await pause(ct);
        }

        if (!await Ready(revisions, latest, ct))
        {
            var refusal = new TimeoutException($"Revision {latest} did not become ready; the revisions stopped for it run again: {string.Join(", ", stopped)}.");
            await Restore(revisions, stopped, latest, refusal, drainPolls, pause);
            throw refusal;
        }

        return latest;
    }

    private static async Task CompleteHandoverTrafficAsync(AppRevisions revisions, string? latest, CancellationToken ct)
    {
        await revisions.SetTrafficToLatest(ct);
        foreach (var revision in await revisions.List(ct))
        {
            if (revision.Active && !string.Equals(revision.Name, latest, StringComparison.Ordinal))
            {
                await revisions.Deactivate(revision.Name, ct);
            }
        }
    }

    private static async Task<bool> Ready(AppRevisions revisions, string? latest, CancellationToken ct)
        => (await revisions.Heads(ct)).LatestReady is { } ready && string.Equals(ready, latest, StringComparison.Ordinal);

    private static async Task Restore(
        AppRevisions revisions,
        List<string> stopped,
        string? failed,
        Exception original,
        int drainPolls,
        Func<CancellationToken, Task> pause)
    {
        List<Exception> failures = [];
        await TryDeactivateFailedRevisionAsync(revisions, stopped, failed, drainPolls, pause, failures);
        await ReactivateStoppedAndPinTrafficAsync(revisions, stopped, failures);
        if (failures.Count > 0)
        {
            throw new AggregateException("The update failed and the stopped revisions could not all be activated again.", [original, .. failures]);
        }
    }

    private static async Task ReactivateStoppedAndPinTrafficAsync(
        AppRevisions revisions,
        List<string> stopped,
        List<Exception> failures)
    {
        foreach (var name in stopped)
        {
            try
            {
                await revisions.Activate(name, CancellationToken.None);
            }
            catch (RequestFailedException again)
            {
                failures.Add(again);
            }
        }

        if (stopped.Count > 0)
        {
            try
            {
                await revisions.SetTrafficToRevision(stopped[^1], CancellationToken.None);
            }
            catch (RequestFailedException again)
            {
                failures.Add(again);
            }
        }
    }

    private static async Task TryDeactivateFailedRevisionAsync(
        AppRevisions revisions,
        List<string> stopped,
        string? failed,
        int drainPolls,
        Func<CancellationToken, Task> pause,
        List<Exception> failures)
    {
        if (failed is null || stopped.Contains(failed, StringComparer.Ordinal))
        {
            return;
        }

        try
        {
            await revisions.Deactivate(failed, CancellationToken.None);
            await WaitFailedDrainAsync(revisions, failed, drainPolls, pause);
        }
        catch (RequestFailedException again)
        {
            failures.Add(again);
        }
    }

    private static async Task WaitFailedDrainAsync(
        AppRevisions revisions,
        string failed,
        int drainPolls,
        Func<CancellationToken, Task> pause)
    {
        var maxRollbackPolls = Math.Min(Math.Max(drainPolls, 0), RollbackDrainMaxPolls);
        for (var poll = 0; poll < maxRollbackPolls; poll++)
        {
            var current = await revisions.List(CancellationToken.None);
            if (!current.Any(revision => string.Equals(revision.Name, failed, StringComparison.Ordinal) && revision.Replicas > 0))
            {
                break;
            }

            await pause(CancellationToken.None);
        }
    }
}
