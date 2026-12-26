namespace IntoChat.Sdk.Tools.Confirmation;

public static class ConfirmationAwaiter
{
    public static async Task<ConfirmationAnswer> ConfirmAsync(
        IBrain brain,
        IConfirmations gate,
        ConfirmationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        await gate.Request(request).WaitAsync(ct).ConfigureAwait(false);
        return await WaitAsync(brain, gate, request.Id, ct).ConfigureAwait(false);
    }

    private static async Task<ConfirmationAnswer> WaitAsync(
        IBrain brain,
        IConfirmations gate,
        string id,
        CancellationToken ct)
    {
        try
        {
            await using var enumerator = brain.On<ConfirmationAnswered>(ct).GetAsyncEnumerator(ct);
            if (await gate.Get(id).WaitAsync(ct).ConfigureAwait(false) is { } existing)
            {
                return existing;
            }

            while (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                if (string.Equals(enumerator.Current.Signal.Answer.Id, id, StringComparison.Ordinal))
                {
                    return enumerator.Current.Signal.Answer;
                }
            }

            return await gate.Get(id).WaitAsync(ct).ConfigureAwait(false) ?? new ConfirmationAnswer(id, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await gate.Cancel(id).ConfigureAwait(false);
            throw;
        }
    }
}
