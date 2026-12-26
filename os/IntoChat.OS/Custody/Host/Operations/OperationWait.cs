using IntoChat.Sdk.Storage.Operations;
namespace IntoChat.Operations;

public static class OperationWait
{
    public static Task<OperationView> For(IOperationsQuery query, OperationId id, CancellationToken ct = default)
        => For(query, id, TimeProvider.System, ct);

    public static async Task<OperationView> For(IOperationsQuery query, OperationId id, TimeProvider time, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(time);
        while (!ct.IsCancellationRequested)
        {
            var view = await query.Read(id, ct).ConfigureAwait(false);
            if (view is { Result: not null })
            {
                return view;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), time, ct).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        throw new OperationCanceledException();
    }
}
