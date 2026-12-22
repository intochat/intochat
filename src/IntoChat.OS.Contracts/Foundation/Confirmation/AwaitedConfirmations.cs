using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Confirmation;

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
        if (immediate is not null) { return immediate; }
        try { return await WaitForOutcomeAsync(plan.Id, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _waiters.Cancel(plan.Id);
            await WithdrawOnCancelAsync(plan.Id).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<ConfirmationResult> WaitForOutcomeAsync(string planId, CancellationToken ct)
    {
        if (await requests.Outcome(planId).WaitAsync(ct).ConfigureAwait(false) is { } outcome) { return outcome; }
        var waitTask = _waiters.WaitFor(planId, ct);
        while (!waitTask.IsCompleted)
        {
            var check = await requests.Outcome(planId).WaitAsync(ct).ConfigureAwait(false);
            if (check is not null) { _waiters.Complete(planId, check); return check; }
            _ = await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromMilliseconds(50), _time, ct)).ConfigureAwait(false);
        }
        return await waitTask.ConfigureAwait(false);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Withdrawal failure during cancellation must not mask OperationCanceledException.")]
    private async Task WithdrawOnCancelAsync(string planId)
    {
        try { await requests.Withdraw(planId).ConfigureAwait(false); }
        catch (Exception error) when (error is not OutOfMemoryException) { Warn_Withdrawing_canceled_confirmation_re(_logger, error); }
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
