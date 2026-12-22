namespace DigitalBrain.Signals.Watch;

internal static class Reaction
{
    public static async Task Run<T>(ISignalWatch brain, Sources sources, Func<CancellationToken, Task> rebuild, CancellationToken cancellationToken)
        where T : DigitalBrain.Signal
    {
        ArgumentNullException.ThrowIfNull(rebuild);
        try
        {
            await foreach (var _ in SourceSet.Open<T>(brain, sources, () => rebuild(cancellationToken), coalesce: true, cancellationToken)
                .WithCancellation(cancellationToken).ConfigureAwait(false))
            { await rebuild(cancellationToken).ConfigureAwait(false); }
        }
        catch (OperationCanceledException error) when (cancellationToken.IsCancellationRequested) { _ = error; }
    }
}
