using DigitalBrain.Capabilities.Compute;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed class GmailLifecycleCoordinator(IGmailNeuronContext context)
{
    internal const string LifecycleReminder = "gmail-lifecycle";
    private static readonly TimeSpan LifecyclePeriod = TimeSpan.FromMinutes(1);
    private const string WatchDetailPrefix = "Gmail push watch ";

    public async Task RecoverLifecycleAsync(CancellationToken ct)
    {
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        if (!context.IsGrantReady) { await RemoveReminderAsync().ConfigureAwait(true); return; }

        var state = context.Snapshot;
        if (state.History is not { } history || history.GrantGeneration != state.GrantGeneration
            || !string.Equals(history.Mailbox, state.BoundMailbox, StringComparison.OrdinalIgnoreCase))
        { await context.SaveStateAsync(static next => next.History = new(next.BoundMailbox!, next.GrantGeneration, null, null, null, false, null)).ConfigureAwait(true); }

        var topic = await context.ReadPubSubTopicAsync(ct).ConfigureAwait(true);
        state = context.Snapshot;
        if (state.Watch is not { } watch || watch.GrantGeneration != state.GrantGeneration || watch.TopicName != topic)
        {
            await context.SaveStateAsync(next => next.Watch = new(next.BoundMailbox!, next.GrantGeneration, topic, null,
                topic is null ? null : context.Clock.GetUtcNow(), topic is null ? GmailWatchStatus.Unconfigured : GmailWatchStatus.RetryPending)).ConfigureAwait(true);
        }

        if (topic is null) { await SetWatchDetailAsync(WatchDetailPrefix + "is disabled because Google Pub/Sub is not configured.").ConfigureAwait(true); }
        await RestoreReminderAsync().ConfigureAwait(true);
    }

    public async Task OnReminderAsync(string reminderName)
    {
        if (reminderName != LifecycleReminder) { return; }
        if (!context.IsGrantReady) { await RemoveReminderAsync().ConfigureAwait(true); return; }
        var state = context.Snapshot;
        var trace = state.History?.Wakeup?.Trace ?? state.History?.Work?.Trace;
        await context.DispatchLifecycleRunAsync(trace, async () =>
        {
            await RecoverLifecycleAsync(CancellationToken.None).ConfigureAwait(true);
            var current = context.Snapshot;
            if (current.History is { } history && (history.Wakeup is not null || history.Work is not null)
                && (history.RetryAt is null || history.RetryAt <= context.Clock.GetUtcNow()))
            { await ProcessHistoryAsync(CancellationToken.None).ConfigureAwait(true); }
            await RenewWatchIfDueAsync(CancellationToken.None).ConfigureAwait(true);
            await RestoreReminderAsync().ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    public async Task<GmailPushAcceptance> AcceptWatchPushAsync(GmailWatchPush push)
    {
        _ = context.RequireCaller();
        if (!GmailPubSub.ValidMailbox(push.EmailAddress) || !GmailPubSub.ValidHistoryId(push.HistoryId)) { return GmailPushAcceptance.Invalid; }
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        var state = context.Snapshot;
        if (!context.IsGrantReady || !string.Equals(state.BoundMailbox, push.EmailAddress, StringComparison.OrdinalIgnoreCase))
        { return GmailPushAcceptance.Ignored; }

        using var trace = context.EnterGoogleTrace(await context.PayerAccountAsync().ConfigureAwait(true));
        await RecoverLifecycleAsync(CancellationToken.None).ConfigureAwait(true);
        await DrainWakeupAsync().ConfigureAwait(true);
        var history = context.Snapshot.History!;
        if (history.Cursor is { } cursor && GmailPubSub.HistoryNumber(push.HistoryId) <= GmailPubSub.HistoryNumber(cursor))
        { return GmailPushAcceptance.Duplicate; }

        var work = history.Work is { } pending
            ? pending with { TargetHistoryId = GmailPubSub.HistoryNumber(push.HistoryId) > GmailPubSub.HistoryNumber(pending.TargetHistoryId) ? push.HistoryId : pending.TargetHistoryId }
            : new GmailHistoryWork(history.Cursor ?? "", push.HistoryId, null, TraceContext.Current!, Guid.NewGuid().ToString("N"));
        await context.SaveStateAsync(next => next.History = history with { Work = work, RetryAt = history.Work is null ? null : history.RetryAt }).ConfigureAwait(true);
        await RestoreReminderAsync().ConfigureAwait(true);
        if (context.Snapshot.History!.RetryAt > context.Clock.GetUtcNow()) { return GmailPushAcceptance.Retryable; }
        return await ProcessHistoryAsync(CancellationToken.None).ConfigureAwait(true);
    }

    private async Task<GmailPushAcceptance> ProcessHistoryAsync(CancellationToken ct)
    {
        await DrainWakeupAsync().ConfigureAwait(true);
        if (context.Snapshot.History?.Work is not { } work) { return GmailPushAcceptance.Duplicate; }
        await ValidateLifecycleTraceAsync(work.Trace).ConfigureAwait(true);
        using var trace = TraceContext.Enter(work.Trace);
        try
        {
            if (work.StartHistoryId.Length == 0) { return await ResyncHistoryAsync(work, ct).ConfigureAwait(true); }
            for (var page = 0; page < 10; page++)
            {
                var (done, acceptance, nextWork) = await ProcessHistoryPageAsync(work, ct).ConfigureAwait(true);
                if (done) { return acceptance; }
                work = nextWork;
            }
            return GmailPushAcceptance.Accepted;
        }
        catch (GmailCredentialException error)
        {
            return await HistoryFailureAsync(new(error.Code == "reconsent_required" ? GoogleApiFailureKind.ReconsentRequired : GoogleApiFailureKind.Unavailable)).ConfigureAwait(true);
        }
    }

    private async Task<(bool Done, GmailPushAcceptance Acceptance, GmailHistoryWork Work)> ProcessHistoryPageAsync(GmailHistoryWork work, CancellationToken ct)
    {
        var result = await context.UseCredentialAsync((credential, token) => context.Api.HistoryAsync(credential.Value,
            context.NewCallContext(work.InvocationId), work.StartHistoryId, work.PageToken, 100, token), ct).ConfigureAwait(true);
        if (result.Value is not { } value)
        {
            var failure = result.Failure!.Kind == GoogleApiFailureKind.NotFound ? await ResyncHistoryAsync(work, ct).ConfigureAwait(true) : await HistoryFailureAsync(result.Failure).ConfigureAwait(true);
            return (true, failure, work);
        }
        if (value.NextPageToken is null)
        {
            if (GmailPubSub.HistoryNumber(value.HistoryId) < GmailPubSub.HistoryNumber(work.StartHistoryId))
            { return (true, await HistoryFailureAsync(new(GoogleApiFailureKind.InvalidResponse)).ConfigureAwait(true), work); }
            await CommitHistoryAsync(value.HistoryId, work, false).ConfigureAwait(true);
            return (true, GmailPushAcceptance.Accepted, work);
        }
        var nextWork = work with { PageToken = value.NextPageToken };
        await context.SaveStateAsync(next => next.History = next.History! with { Work = nextWork, RetryAt = null }).ConfigureAwait(true);
        return (false, GmailPushAcceptance.Accepted, nextWork);
    }

    private async Task<GmailPushAcceptance> ResyncHistoryAsync(GmailHistoryWork work, CancellationToken ct)
    {
        var result = await context.UseCredentialAsync((credential, token) => context.Api.ProfileAsync(credential.Value, context.NewCallContext(work.InvocationId), token), ct).ConfigureAwait(true);
        if (result.Value is not { } profile) { return await HistoryFailureAsync(result.Failure!).ConfigureAwait(true); }
        if (!string.Equals(profile.EmailAddress, context.Snapshot.BoundMailbox, StringComparison.OrdinalIgnoreCase))
        { return await HistoryFailureAsync(new(GoogleApiFailureKind.ReconsentRequired)).ConfigureAwait(true); }
        await CommitHistoryAsync(profile.HistoryId, work, true).ConfigureAwait(true);
        await context.MarkFailingAsync("Gmail history expired or was unavailable. A fresh baseline was recorded; bounded mailbox reconciliation is needed for earlier changes.").ConfigureAwait(true);
        return GmailPushAcceptance.Accepted;
    }

    private async Task CommitHistoryAsync(string historyId, GmailHistoryWork work, bool resync)
    {
        var behindTarget = GmailPubSub.HistoryNumber(historyId) < GmailPubSub.HistoryNumber(work.TargetHistoryId);
        await context.SaveStateAsync(next =>
        {
            var history = next.History!;
            var advanced = history.Cursor is null || GmailPubSub.HistoryNumber(historyId) != GmailPubSub.HistoryNumber(history.Cursor);
            next.History = history with
            {
                Cursor = historyId,
                Work = behindTarget ? work with { StartHistoryId = historyId, PageToken = null } : null,
                Wakeup = advanced || resync ? new(historyId, work.Trace) : null,
                ResyncRequired = history.ResyncRequired || resync,
                RetryAt = behindTarget ? context.Clock.GetUtcNow().Add(LifecyclePeriod) : null,
            };
        }).ConfigureAwait(true);
        await DrainWakeupAsync().ConfigureAwait(true);
        await RestoreReminderAsync().ConfigureAwait(true);
    }

    public async Task DrainWakeupAsync()
    {
        var state = context.Snapshot;
        if (state.History?.Wakeup is not { } wakeup) { return; }
        await ValidateLifecycleTraceAsync(wakeup.Trace).ConfigureAwait(true);
        using var trace = TraceContext.Enter(wakeup.Trace);
        await context.DispatchWakeupAsync(new MailReceived(state.History.Mailbox, wakeup.HistoryId)).ConfigureAwait(true);
        await context.SaveStateAsync(static next => next.History = next.History! with { Wakeup = null }).ConfigureAwait(true);
    }

    private async Task<GmailPushAcceptance> HistoryFailureAsync(GoogleApiFailure failure)
    {
        await context.SaveStateAsync(next => next.History = next.History! with { RetryAt = failure.RetryAt ?? context.Clock.GetUtcNow().Add(LifecyclePeriod) }).ConfigureAwait(true);
        if (failure.Kind is GoogleApiFailureKind.ReconsentRequired or GoogleApiFailureKind.Forbidden)
        {
            await context.MarkExpiredAsync("Google refused the Gmail token. Reconnect Gmail.").ConfigureAwait(true);
            return GmailPushAcceptance.Ignored;
        }
        return GmailPushAcceptance.Retryable;
    }

    public async Task RenewWatchIfDueAsync(CancellationToken ct)
    {
        var state = context.Snapshot;
        if (!context.IsGrantReady || state.Watch is not { TopicName: { } topic, NextActionAt: { } due } watch || due > context.Clock.GetUtcNow()) { return; }
        GoogleApiResult<GoogleWatch> result;
        try { result = await context.UseCredentialAsync((credential, token) => context.Api.WatchAsync(credential.Value, context.NewCallContext(), topic, token), ct).ConfigureAwait(true); }
        catch (GmailCredentialException error)
        { result = new(null, new(error.Code == "reconsent_required" ? GoogleApiFailureKind.ReconsentRequired : GoogleApiFailureKind.Unavailable), null); }

        await ApplyWatchRenewalAsync(watch, result).ConfigureAwait(true);
        await RestoreReminderAsync().ConfigureAwait(true);
    }

    private async Task ApplyWatchRenewalAsync(GmailWatchState watch, GoogleApiResult<GoogleWatch> result)
    {
        var now = context.Clock.GetUtcNow();
        if (result.Value is { } value && value.ExpiresAt > now)
        {
            var dueAt = value.ExpiresAt.AddHours(-1);
            if (dueAt > now.AddDays(1)) { dueAt = now.AddDays(1); }
            if (dueAt <= now) { dueAt = now.Add(LifecyclePeriod); }
            await context.SaveStateAsync(next =>
            {
                next.Watch = watch with { ExpiresAt = value.ExpiresAt, NextActionAt = dueAt, Status = GmailWatchStatus.Active };
                if (next.History is { Cursor: null } history) { next.History = history with { Cursor = value.HistoryId }; }
            }).ConfigureAwait(true);
            await SetWatchDetailAsync(null).ConfigureAwait(true);
        }
        else if (result.Failure?.Kind == GoogleApiFailureKind.ReconsentRequired)
        {
            await context.SaveStateAsync(next => next.Watch = watch with { NextActionAt = null, Status = GmailWatchStatus.Stopped }).ConfigureAwait(true);
            await context.MarkExpiredAsync("Google refused the Gmail token. Reconnect Gmail.").ConfigureAwait(true);
        }
        else
        {
            await context.SaveStateAsync(next => next.Watch = watch with { NextActionAt = result.Failure?.RetryAt ?? now.Add(LifecyclePeriod), Status = GmailWatchStatus.RetryPending }).ConfigureAwait(true);
            await SetWatchDetailAsync(WatchDetailPrefix + "could not be renewed. A retry is scheduled.").ConfigureAwait(true);
        }
    }

    public async Task RestoreReminderAsync()
    {
        var state = context.Snapshot;
        var needed = context.IsGrantReady && (state.Watch is { TopicName: not null, NextActionAt: not null } || state.History is { Work: not null } or { Wakeup: not null });
        if (!needed) { await RemoveReminderAsync().ConfigureAwait(true); return; }
        if (!(await context.Reminders.Names().ConfigureAwait(true)).Contains(LifecycleReminder))
        { await context.Reminders.Start(LifecycleReminder, LifecyclePeriod, LifecyclePeriod).ConfigureAwait(true); }
    }

    public async Task RemoveReminderAsync()
    {
        if ((await context.Reminders.Names().ConfigureAwait(true)).Contains(LifecycleReminder))
        { await context.Reminders.Stop(LifecycleReminder).ConfigureAwait(true); }
    }

    private Task SetWatchDetailAsync(string? detail)
    {
        var state = context.Snapshot;
        return state.Detail == detail || (state.Detail is { } existing && !existing.StartsWith(WatchDetailPrefix, StringComparison.Ordinal))
            ? Task.CompletedTask
            : context.SaveStateTransformAsync(next => next with { Detail = detail });
    }

    private async Task ValidateLifecycleTraceAsync(Trace trace)
    {
        var payer = await context.PayerAccountAsync().ConfigureAwait(true);
        if (trace.BrainId != context.BrainId || trace.PayerAccountId != payer)
        { throw new UnauthorizedAccessException("The stored Gmail work belongs to another owner."); }
    }
}
