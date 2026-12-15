using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Confirmation;

/// <summary>
/// Adapter implementing <see cref="IConfirmations"/> over <see cref="IConfirmationRequests"/> and <see cref="IConfirmationInbox"/>
/// for callers expecting a blocking asynchronous task.
/// </summary>
public sealed partial class AwaitedConfirmations(
    IConfirmationRequests requests,
    IConfirmationInbox inbox,
    ConfirmationPolicy policy,
    ApprovalWaiters? waiters = null,
    TimeProvider? time = null,
    ILogger<AwaitedConfirmations>? logger = null) : IConfirmations
{
    private readonly ApprovalWaiters _waiters = waiters ?? new ApprovalWaiters();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AwaitedConfirmations>.Instance;

    public ConfirmationPolicy Policy => policy;

    public async Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ct.ThrowIfCancellationRequested();

        var immediate = await requests.Request(plan).WaitAsync(ct).ConfigureAwait(false);
        if (immediate is not null)
        {
            return immediate;
        }

        try
        {
            var outcome = await requests.Outcome(plan.Id).WaitAsync(ct).ConfigureAwait(false);
            if (outcome is not null)
            {
                return outcome;
            }

            var waitTask = _waiters.WaitFor(plan.Id, ct);
            while (!waitTask.IsCompleted)
            {
                var check = await requests.Outcome(plan.Id).WaitAsync(ct).ConfigureAwait(false);
                if (check is not null)
                {
                    _waiters.Complete(plan.Id, check);
                    return check;
                }
                await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromMilliseconds(50), _time, ct)).ConfigureAwait(false);
            }
            return await waitTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _waiters.Cancel(plan.Id);
#pragma warning disable CA1031
            try { await requests.Withdraw(plan.Id).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Warn_Withdrawing_canceled_confirmation_re(_logger, error);
            }
#pragma warning restore CA1031
            throw;
        }
    }

    public Task Resolve(string planId, bool approve, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ct.ThrowIfCancellationRequested();
        return inbox.Resolve(planId, approve);
    }

    public Task ResolveOption(string planId, int optionIndex, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ct.ThrowIfCancellationRequested();
        return inbox.ResolveOption(planId, optionIndex);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Withdrawing canceled confirmation request failed.")]
    private static partial void Warn_Withdrawing_canceled_confirmation_re(ILogger logger, Exception exception);
}
