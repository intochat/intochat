using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed class GmailLifecycleCoordinator(
    Func<IServiceProvider> services,
    Func<IGmailApi> api,
    Func<GmailState> snapshot,
    Func<string> brainId,
    Func<string> fullKey,
    Func<bool> isGrantReady,
    Func<TimeProvider> clock,
    Func<IReminders> reminders,
    Action requireCaller,
    Func<Task> ensureGrantBinding,
    Func<Action<GmailState>, Task> saveStateMutate,
    Func<Func<GmailState, GmailState>, Task> saveStateTransform,
    Func<string, Task> markFailing,
    Func<string, Task> markExpired,
    Func<MailReceived, Task> dispatchWakeup,
    Func<Task<string>> payerAccount,
    Func<string, IDisposable> enterGoogleTrace,
    Func<string?, GoogleCallContext> newCallContext,
    Func<Func<Credential, CancellationToken, Task<GoogleApiResult<GoogleHistoryPage>>>, CancellationToken, Task<GoogleApiResult<GoogleHistoryPage>>> useCredentialHistory,
    Func<Func<Credential, CancellationToken, Task<GoogleApiResult<GoogleProfile>>>, CancellationToken, Task<GoogleApiResult<GoogleProfile>>> useCredentialProfile,
    Func<Func<Credential, CancellationToken, Task<GoogleApiResult<GoogleWatch>>>, CancellationToken, Task<GoogleApiResult<GoogleWatch>>> useCredentialWatch)
{
    internal const string LifecycleReminder = "gmail-lifecycle";
    private static readonly TimeSpan LifecyclePeriod = TimeSpan.FromMinutes(1);
    private const string WatchDetailPrefix = "Gmail push watch ";

    public async Task RecoverLifecycleAsync(CancellationToken ct)
    {
        await ensureGrantBinding().ConfigureAwait(true);
        if (!isGrantReady()) { await RemoveReminderAsync().ConfigureAwait(true); return; }
        var state = snapshot();
        if (state.History is not { } history || history.GrantGeneration != state.GrantGeneration
            || !string.Equals(history.Mailbox, state.BoundMailbox, StringComparison.OrdinalIgnoreCase))
        { await saveStateMutate(next => next.History = new(next.BoundMailbox!, next.GrantGeneration, null, null, null, false, null)).ConfigureAwait(true); }
        var topic = await ReadWatchTopicAsync(ct).ConfigureAwait(true);
        state = snapshot();
        if (state.Watch is not { } watch || watch.GrantGeneration != state.GrantGeneration || watch.TopicName != topic)
        {
            await saveStateMutate(next => next.Watch = new(next.BoundMailbox!, next.GrantGeneration, topic, null,
                topic is null ? null : clock().GetUtcNow(), topic is null ? GmailWatchStatus.Unconfigured : GmailWatchStatus.RetryPending)).ConfigureAwait(true);
        }
        if (topic is null) { await SetWatchDetailAsync(WatchDetailPrefix + "is disabled because Google Pub/Sub is not configured.").ConfigureAwait(true); }
        await RestoreReminderAsync().ConfigureAwait(true);
    }

    public async Task OnReminderAsync(string reminderName)
    {
        if (reminderName != LifecycleReminder) { return; }
        if (!isGrantReady()) { await RemoveReminderAsync().ConfigureAwait(true); return; }
        var state = snapshot();
        var trace = state.History?.Wakeup?.Trace ?? state.History?.Work?.Trace;
        await services().GetRequiredService<IBrainOwnerDispatch>().RunAsync(brainId(), fullKey(), async () =>
        {
            await RecoverLifecycleAsync(CancellationToken.None).ConfigureAwait(true);
            var current = snapshot();
            if (current.History is { } history && (history.Wakeup is not null || history.Work is not null)
                && (history.RetryAt is null || history.RetryAt <= clock().GetUtcNow()))
            { await ProcessHistoryAsync(CancellationToken.None).ConfigureAwait(true); }
            await RenewWatchIfDueAsync(CancellationToken.None).ConfigureAwait(true);
            await RestoreReminderAsync().ConfigureAwait(true);
        }, trace, CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<GmailPushAcceptance> AcceptWatchPushAsync(GmailWatchPush push)
    {
        requireCaller();
        if (!GmailPubSub.ValidMailbox(push.EmailAddress) || !GmailPubSub.ValidHistoryId(push.HistoryId))
        { return GmailPushAcceptance.Invalid; }
        await ensureGrantBinding().ConfigureAwait(true);
        var state = snapshot();
        if (!isGrantReady() || !string.Equals(state.BoundMailbox, push.EmailAddress, StringComparison.OrdinalIgnoreCase))
        { return GmailPushAcceptance.Ignored; }
        using var trace = enterGoogleTrace(await payerAccount().ConfigureAwait(true));
        await RecoverLifecycleAsync(CancellationToken.None).ConfigureAwait(true);
        await DrainWakeupAsync().ConfigureAwait(true);
        var history = snapshot().History!;
        if (history.Cursor is { } cursor && GmailPubSub.HistoryNumber(push.HistoryId) <= GmailPubSub.HistoryNumber(cursor))
        { return GmailPushAcceptance.Duplicate; }
        var work = history.Work is { } pending
            ? pending with { TargetHistoryId = GmailPubSub.HistoryNumber(push.HistoryId) > GmailPubSub.HistoryNumber(pending.TargetHistoryId) ? push.HistoryId : pending.TargetHistoryId }
            : new GmailHistoryWork(history.Cursor ?? "", push.HistoryId, null, TraceContext.Current!, Guid.NewGuid().ToString("N"));
        await saveStateMutate(next => next.History = history with { Work = work, RetryAt = history.Work is null ? null : history.RetryAt }).ConfigureAwait(true);
        await RestoreReminderAsync().ConfigureAwait(true);
        if (snapshot().History!.RetryAt > clock().GetUtcNow()) { return GmailPushAcceptance.Retryable; }
        return await ProcessHistoryAsync(CancellationToken.None).ConfigureAwait(true);
    }

    private async Task<GmailPushAcceptance> ProcessHistoryAsync(CancellationToken ct)
    {
        await DrainWakeupAsync().ConfigureAwait(true);
        if (snapshot().History?.Work is not { } work) { return GmailPushAcceptance.Duplicate; }
        await ValidateLifecycleTraceAsync(work.Trace).ConfigureAwait(true);
        using var trace = TraceContext.Enter(work.Trace);
        try
        {
            if (work.StartHistoryId.Length == 0) { return await ResyncHistoryAsync(work, ct).ConfigureAwait(true); }
            for (var page = 0; page < 10; page++)
            {
                var result = await useCredentialHistory((credential, token) => api().HistoryAsync(credential.Value,
                    newCallContext(work.InvocationId), work.StartHistoryId, work.PageToken, 100, token), ct).ConfigureAwait(true);
                if (result.Value is not { } value)
                {
                    if (result.Failure!.Kind == GoogleApiFailureKind.NotFound) { return await ResyncHistoryAsync(work, ct).ConfigureAwait(true); }
                    return await HistoryFailureAsync(result.Failure).ConfigureAwait(true);
                }
                if (value.NextPageToken is null)
                {
                    if (GmailPubSub.HistoryNumber(value.HistoryId) < GmailPubSub.HistoryNumber(work.StartHistoryId))
                    { return await HistoryFailureAsync(new(GoogleApiFailureKind.InvalidResponse)).ConfigureAwait(true); }
                    await CommitHistoryAsync(value.HistoryId, work, false).ConfigureAwait(true);
                    return GmailPushAcceptance.Accepted;
                }
                work = work with { PageToken = value.NextPageToken };
                await saveStateMutate(next => next.History = next.History! with { Work = work, RetryAt = null }).ConfigureAwait(true);
            }
            return GmailPushAcceptance.Accepted;
        }
        catch (GmailCredentialException error)
        {
            return await HistoryFailureAsync(new(error.Code == "reconsent_required"
                ? GoogleApiFailureKind.ReconsentRequired : GoogleApiFailureKind.Unavailable)).ConfigureAwait(true);
        }
    }

    private async Task<GmailPushAcceptance> ResyncHistoryAsync(GmailHistoryWork work, CancellationToken ct)
    {
        var result = await useCredentialProfile((credential, token) => api().ProfileAsync(credential.Value, newCallContext(work.InvocationId), token), ct).ConfigureAwait(true);
        if (result.Value is not { } profile) { return await HistoryFailureAsync(result.Failure!).ConfigureAwait(true); }
        if (!string.Equals(profile.EmailAddress, snapshot().BoundMailbox, StringComparison.OrdinalIgnoreCase))
        { return await HistoryFailureAsync(new(GoogleApiFailureKind.ReconsentRequired)).ConfigureAwait(true); }
        await CommitHistoryAsync(profile.HistoryId, work, true).ConfigureAwait(true);
        await markFailing("Gmail history expired or was unavailable. A fresh baseline was recorded; bounded mailbox reconciliation is needed for earlier changes.").ConfigureAwait(true);
        return GmailPushAcceptance.Accepted;
    }

    private async Task CommitHistoryAsync(string historyId, GmailHistoryWork work, bool resync)
    {
        var behindTarget = GmailPubSub.HistoryNumber(historyId) < GmailPubSub.HistoryNumber(work.TargetHistoryId);
        await saveStateMutate(next =>
        {
            var history = next.History!;
            var advanced = history.Cursor is null || GmailPubSub.HistoryNumber(historyId) != GmailPubSub.HistoryNumber(history.Cursor);
            next.History = history with
            {
                Cursor = historyId,
                Work = behindTarget ? work with { StartHistoryId = historyId, PageToken = null } : null,
                Wakeup = advanced || resync ? new(historyId, work.Trace) : null,
                ResyncRequired = history.ResyncRequired || resync,
                RetryAt = behindTarget ? clock().GetUtcNow().Add(LifecyclePeriod) : null,
            };
        }).ConfigureAwait(true);
        await DrainWakeupAsync().ConfigureAwait(true);
        await RestoreReminderAsync().ConfigureAwait(true);
    }

    public async Task DrainWakeupAsync()
    {
        var state = snapshot();
        if (state.History?.Wakeup is not { } wakeup) { return; }
        await ValidateLifecycleTraceAsync(wakeup.Trace).ConfigureAwait(true);
        using var trace = TraceContext.Enter(wakeup.Trace);
        var signal = new MailReceived(state.History.Mailbox, wakeup.HistoryId);
        await dispatchWakeup(signal).ConfigureAwait(true);
        await saveStateMutate(next => next.History = next.History! with { Wakeup = null }).ConfigureAwait(true);
    }

    private async Task<GmailPushAcceptance> HistoryFailureAsync(GoogleApiFailure failure)
    {
        await saveStateMutate(next => next.History = next.History! with
        { RetryAt = failure.RetryAt ?? clock().GetUtcNow().Add(LifecyclePeriod) }).ConfigureAwait(true);
        if (failure.Kind is GoogleApiFailureKind.ReconsentRequired or GoogleApiFailureKind.Forbidden)
        {
            await markExpired("Google refused the Gmail token. Reconnect Gmail.").ConfigureAwait(true);
            return GmailPushAcceptance.Ignored;
        }
        return GmailPushAcceptance.Retryable;
    }

    public async Task RenewWatchIfDueAsync(CancellationToken ct)
    {
        var state = snapshot();
        if (!isGrantReady() || state.Watch is not { TopicName: { } topic, NextActionAt: { } due } watch
            || due > clock().GetUtcNow()) { return; }
        GoogleApiResult<GoogleWatch> result;
        try
        {
            result = await useCredentialWatch((credential, token) => api().WatchAsync(credential.Value, newCallContext(null), topic, token), ct).ConfigureAwait(true);
        }
        catch (GmailCredentialException error)
        {
            result = new(null, new(error.Code == "reconsent_required" ? GoogleApiFailureKind.ReconsentRequired : GoogleApiFailureKind.Unavailable), null);
        }
        var now = clock().GetUtcNow();
        if (result.Value is { } value && value.ExpiresAt > now)
        {
            var dueAt = value.ExpiresAt.AddHours(-1);
            if (dueAt > now.AddDays(1)) { dueAt = now.AddDays(1); }
            if (dueAt <= now) { dueAt = now.Add(LifecyclePeriod); }
            await saveStateMutate(next =>
            {
                next.Watch = watch with { ExpiresAt = value.ExpiresAt, NextActionAt = dueAt, Status = GmailWatchStatus.Active };
                if (next.History is { Cursor: null } history) { next.History = history with { Cursor = value.HistoryId }; }
            }).ConfigureAwait(true);
            await SetWatchDetailAsync(null).ConfigureAwait(true);
        }
        else if (result.Failure?.Kind == GoogleApiFailureKind.ReconsentRequired)
        {
            await saveStateMutate(next => next.Watch = watch with
            { NextActionAt = null, Status = GmailWatchStatus.Stopped }).ConfigureAwait(true);
            await markExpired("Google refused the Gmail token. Reconnect Gmail.").ConfigureAwait(true);
        }
        else
        {
            await saveStateMutate(next => next.Watch = watch with
            { NextActionAt = result.Failure?.RetryAt ?? now.Add(LifecyclePeriod), Status = GmailWatchStatus.RetryPending }).ConfigureAwait(true);
            await SetWatchDetailAsync(WatchDetailPrefix + "could not be renewed. A retry is scheduled.").ConfigureAwait(true);
        }
        await RestoreReminderAsync().ConfigureAwait(true);
    }

    private async Task<string?> ReadWatchTopicAsync(CancellationToken ct)
    {
        var integration = await services().GetRequiredService<IModuleIntegrations<GmailModule>>().Get("google-pubsub").ReadAsync(ct).ConfigureAwait(true);
        return integration.Status == IntegrationStatus.Ready && integration.Settings.TryGetValue("TopicName", out var topic)
            && !string.IsNullOrWhiteSpace(topic) ? topic : null;
    }

    public async Task RestoreReminderAsync()
    {
        var state = snapshot();
        var needed = isGrantReady() && (state.Watch is { TopicName: not null, NextActionAt: not null }
            || state.History is { Work: not null } or { Wakeup: not null });
        if (!needed) { await RemoveReminderAsync().ConfigureAwait(true); return; }
        var rem = reminders();
        if (!(await rem.Names().ConfigureAwait(true)).Contains(LifecycleReminder))
        { await rem.Start(LifecycleReminder, LifecyclePeriod, LifecyclePeriod).ConfigureAwait(true); }
    }

    public async Task RemoveReminderAsync()
    {
        var rem = reminders();
        if ((await rem.Names().ConfigureAwait(true)).Contains(LifecycleReminder))
        { await rem.Stop(LifecycleReminder).ConfigureAwait(true); }
    }

    private Task SetWatchDetailAsync(string? detail)
    {
        var state = snapshot();
        return state.Detail == detail || state.Detail is { } existing && !existing.StartsWith(WatchDetailPrefix, StringComparison.Ordinal)
            ? Task.CompletedTask : saveStateTransform(next => next with { Detail = detail });
    }

    private async Task ValidateLifecycleTraceAsync(Trace trace)
    {
        var payer = await payerAccount().ConfigureAwait(true);
        if (trace.BrainId != brainId() || trace.PayerAccountId != payer)
        { throw new UnauthorizedAccessException("The stored Gmail work belongs to another owner."); }
    }
}
