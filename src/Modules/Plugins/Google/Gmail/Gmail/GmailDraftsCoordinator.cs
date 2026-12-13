using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Limits;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed class GmailDraftsCoordinator(
    Func<IGmailApi> api,
    Func<IPolicies> policies,
    Func<ILogger> logger,
    Func<GmailState> snapshot,
    Func<TimeProvider> clock,
    Func<string> callerScope,
    Func<Task> ensureGrantBinding,
    Func<bool, GmailFailure?> grantFailure,
    Func<Action<GmailState>, Task> saveState,
    Func<Task<string>> payerAccount,
    Func<string, IDisposable> enterGoogleTrace,
    Func<string?, GoogleCallContext> newCallContext,
    Func<Func<Credential, CancellationToken, Task<GmailDraftCreationResult>>, CancellationToken, Task<GmailDraftCreationResult>> useCredentialDraft,
    Func<GoogleApiFailure, GmailFailure> providerFailure,
    Func<string, DateTimeOffset?, GmailFailure> failure)
{
    private const int MaximumDraftEntries = 100;
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ReceiptLifetime = TimeSpan.FromHours(24);
    private readonly Dictionary<string, GmailDraftOperation> _uncertainOutcomes = new(StringComparer.Ordinal);

    public async Task<GmailDraftPreviewResult> PreviewDraftAsync(GmailDraftRequest request, CancellationToken ct)
    {
        var caller = callerScope();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailDraftPreviewResult.FromFailure(invalid); }
        await ensureGrantBinding().ConfigureAwait(true);
        if (grantFailure(false) is { } unavailable) { return GmailDraftPreviewResult.FromFailure(unavailable); }
        var now = clock().GetUtcNow();
        var state = snapshot();
        var retained = state.DraftPreviews.Where(preview => preview.Value.ExpiresAt > now).ToArray();
        if (retained.Length >= MaximumDraftEntries)
        { return GmailDraftPreviewResult.FromFailure(failure("rate_limited", retained.Min(preview => preview.Value.ExpiresAt))); }
        var value = new GmailPreparedDraft(Guid.NewGuid().ToString("N"), [.. request.To], [.. request.Cc], [.. request.Bcc],
            request.Subject, request.Body, now + PreviewLifetime);
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.GmailDraftRequest)));
        var stored = new GmailStoredPreview(value, caller, state.BoundMailbox!, state.GrantGeneration, digest);
        ct.ThrowIfCancellationRequested();
        await saveState(next => next.DraftPreviews = [.. retained, stored]).ConfigureAwait(true);
        return GmailDraftPreviewResult.FromValue(value);
    }

    public async Task<GmailDraftOperationResult> GetDraftOperationAsync(GmailDraftOperationRequest request, CancellationToken ct)
    {
        var caller = callerScope();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailDraftOperationResult.FromFailure(invalid); }
        await ensureGrantBinding().ConfigureAwait(true);
        var operation = FindOperation(request.RequestId, clock().GetUtcNow());
        return operation is not null && operation.CallerScope == caller
            ? GmailDraftOperationResult.FromValue(CurrentOutcome(operation))
            : GmailDraftOperationResult.FromFailure(failure("not_found", null));
    }

    public async Task<GmailDraftCreationResult> CreateDraftAsync(GmailCreateDraftRequest request, CancellationToken ct)
    {
        var caller = callerScope();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailDraftCreationResult.FromFailure(invalid); }
        await ensureGrantBinding().ConfigureAwait(true);
        var now = clock().GetUtcNow();
        if (FindOperation(request.RequestId, now) is { } existing)
        {
            if (existing.CallerScope != caller) { return GmailDraftCreationResult.FromFailure(failure("not_found", null)); }
            return existing.Value.PreviewId == request.PreviewId
                ? GmailDraftCreationResult.FromValue(CurrentOutcome(existing))
                : GmailDraftCreationResult.FromFailure(failure("request_conflict", null));
        }
        var state = snapshot();
        var preview = state.DraftPreviews.FirstOrDefault(candidate => candidate.Value.PreviewId == request.PreviewId);
        if (preview is null || preview.CallerScope != caller) { return GmailDraftCreationResult.FromFailure(failure("not_found", null)); }
        if (preview.RequestId is not null) { return GmailDraftCreationResult.FromFailure(failure("request_conflict", null)); }
        if (preview.Value.ExpiresAt <= now) { return GmailDraftCreationResult.FromFailure(failure("preview_expired", null)); }
        if (grantFailure(true) is { } unavailable) { return GmailDraftCreationResult.FromFailure(unavailable); }
        if (preview.GrantGeneration != state.GrantGeneration || preview.Mailbox != state.BoundMailbox)
        { return GmailDraftCreationResult.FromFailure(failure("request_conflict", null)); }
        var retained = RetainedOperations(now);
        if (retained.Length >= MaximumDraftEntries)
        {
            var retryAt = retained.Min(operation => operation.Value.RetainUntil);
            return GmailDraftCreationResult.FromFailure(failure("rate_limited", retryAt));
        }
        var prepared = preview.Value;
        var mime = await GmailDraftPayload.EncodeAsync(prepared.To, prepared.Cc, prepared.Bcc, prepared.Subject, prepared.Body, ct).ConfigureAwait(true);
        using var trace = enterGoogleTrace(await payerAccount().ConfigureAwait(true));
        var context = newCallContext(null);
        var accounting = new GmailDraftAccounting(TraceContext.Current!.TraceId, context.InvocationId, GmailAccountingStatus.Pending);
        try
        {
            return await useCredentialDraft(async (credential, cancellation) =>
            {
                if (grantFailure(true) is { } changedGrant) { return GmailDraftCreationResult.FromFailure(changedGrant); }
                cancellation.ThrowIfCancellationRequested();
                var decisions = await AllowRecipientsAsync(prepared, cancellation).ConfigureAwait(true);
                var pending = new GmailDraftOperation(request.RequestId, prepared.PreviewId, preview.Mailbox,
                    GmailDraftOperationStatus.Pending, null, null, now, now, null, accounting);
                var receipt = new GmailStoredOperation(pending, caller, preview.GrantGeneration, preview.Digest);
                try
                {
                    await saveState(next =>
                    {
                        next.DraftPreviews = [.. next.DraftPreviews.Select(candidate => candidate.Value.PreviewId == prepared.PreviewId
                            ? candidate with { RequestId = request.RequestId } : candidate)];
                        next.DraftOperations = [.. retained, receipt];
                    }).ConfigureAwait(true);
                }
                catch
                {
                    await ReleaseAsync(decisions).ConfigureAwait(true);
                    throw;
                }
                if (cancellation.IsCancellationRequested)
                {
                    await ReleaseAsync(decisions).ConfigureAwait(true);
                    await PersistDraftOutcomeAsync(receipt, FinalOutcome(pending, GmailDraftOperationStatus.Failed,
                        failure("cancelled_before_dispatch", null), accounting with { Status = GmailAccountingStatus.CancelledBeforeDispatch })).ConfigureAwait(true);
                    cancellation.ThrowIfCancellationRequested();
                }
                GoogleDraftWriteResult result;
                try { result = await api().CreateDraftAsync(credential.Value, context, mime, cancellation).ConfigureAwait(true); }
                catch (BudgetExhaustedException)
                {
                    await ReleaseAsync(decisions).ConfigureAwait(true);
                    var denied = await PersistDraftOutcomeAsync(receipt, FinalOutcome(pending, GmailDraftOperationStatus.Failed,
                        failure("budget_exhausted", null), accounting with { Status = GmailAccountingStatus.CancelledBeforeDispatch })).ConfigureAwait(true);
                    return GmailDraftCreationResult.FromValue(denied);
                }
                catch
                {
                    await PersistDraftOutcomeAsync(receipt, FinalOutcome(pending, GmailDraftOperationStatus.Unknown, failure("outcome_unknown", null), accounting)).ConfigureAwait(true);
                    throw;
                }
                if (result.Outcome is GoogleWriteOutcome.Rejected or GoogleWriteOutcome.NotDispatched)
                {
                    await ReleaseAsync(decisions).ConfigureAwait(true);
                }
                var accounted = accounting with
                {
                    Status = result.Accounting?.Status switch
                    {
                        ExternalAccountingStatus.Settled => GmailAccountingStatus.Settled,
                        ExternalAccountingStatus.CancelledBeforeDispatch => GmailAccountingStatus.CancelledBeforeDispatch,
                        _ => GmailAccountingStatus.Pending,
                    }
                };
                var completed = result.Outcome switch
                {
                    GoogleWriteOutcome.Succeeded => FinalOutcome(pending, GmailDraftOperationStatus.Completed, null, accounted, result.DraftId),
                    GoogleWriteOutcome.Rejected => FinalOutcome(pending, GmailDraftOperationStatus.Failed, providerFailure(result.Failure!), accounted),
                    GoogleWriteOutcome.NotDispatched => FinalOutcome(pending, GmailDraftOperationStatus.Failed,
                        result.CancellationRequested ? failure("cancelled_before_dispatch", null) : result.Failure is { } fail ? providerFailure(fail) : failure("provider_unavailable", null),
                        accounted with { Status = GmailAccountingStatus.CancelledBeforeDispatch }),
                    _ => FinalOutcome(pending, GmailDraftOperationStatus.Unknown, failure("outcome_unknown", null), accounted),
                };
                var saved = await PersistDraftOutcomeAsync(receipt, completed).ConfigureAwait(true);
                if (result.CancellationRequested && result.Outcome != GoogleWriteOutcome.Succeeded)
                { throw new OperationCanceledException(cancellation); }
                return GmailDraftCreationResult.FromValue(saved);
            }, ct).ConfigureAwait(true);
        }
        catch (GmailCredentialException error) { return GmailDraftCreationResult.FromFailure(failure(error.Code, null)); }
        catch (BudgetExhaustedException) { return GmailDraftCreationResult.FromFailure(failure("budget_exhausted", null)); }
    }

    private async Task<IReadOnlyList<string>> AllowRecipientsAsync(GmailPreparedDraft prepared, CancellationToken ct)
    {
        var policyStore = policies();
        var decisions = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (field, addresses) in new (string, IEnumerable<string>)[] { ("To", prepared.To), ("Cc", prepared.Cc), ("Bcc", prepared.Bcc) })
        {
            foreach (var address in addresses)
            {
                if (!seen.Add(address)) { continue; }
                var decision = await policyStore.Allow("gmail.draft.create", 1m, new Dictionary<string, string>
                {
                    ["To"] = address,
                    ["Field"] = field,
                    ["Subject"] = prepared.Subject,
                }, ct).ConfigureAwait(true);
                if (!decision.Allowed)
                {
                    await ReleaseAsync(decisions).ConfigureAwait(true);
                    PolicyGuard.Require(decision);
                }
                decisions.Add(decision.DecisionId);
            }
        }
        return decisions;
    }

    private async Task ReleaseAsync(IReadOnlyList<string> decisions)
    {
        var policyStore = policies();
        foreach (var decision in decisions) { await policyStore.Release(decision, CancellationToken.None).ConfigureAwait(true); }
    }

    private GmailStoredOperation[] RetainedOperations(DateTimeOffset now)
        => [.. snapshot().DraftOperations.Where(operation => operation.Value.RetainUntil is null || operation.Value.RetainUntil > now)];

    private GmailStoredOperation? FindOperation(string requestId, DateTimeOffset now)
        => snapshot().DraftOperations.FirstOrDefault(operation => operation.Value.RequestId == requestId
            && (operation.Value.RetainUntil is null || operation.Value.RetainUntil > now));

    private GmailDraftOperation CurrentOutcome(GmailStoredOperation operation)
        => _uncertainOutcomes.GetValueOrDefault(operation.Value.RequestId) ?? operation.Value;

    private GmailDraftOperation FinalOutcome(GmailDraftOperation pending, GmailDraftOperationStatus status,
        GmailFailure? fail, GmailDraftAccounting accounting, string? draftId = null)
    {
        var now = clock().GetUtcNow();
        return pending with
        {
            Status = status,
            Failure = fail,
            DraftId = draftId,
            Accounting = accounting,
            UpdatedAt = now,
            RetainUntil = status is GmailDraftOperationStatus.Completed or GmailDraftOperationStatus.Failed ? now + ReceiptLifetime : null
        };
    }

    private async Task<GmailDraftOperation> PersistDraftOutcomeAsync(GmailStoredOperation receipt, GmailDraftOperation outcome)
    {
        Task Persist(GmailDraftOperation value) => saveState(next => next.DraftOperations = [.. next.DraftOperations.Select(operation =>
            operation.Value.RequestId == receipt.Value.RequestId ? operation with { Value = value } : operation)]);
        try { await Persist(outcome).ConfigureAwait(true); return outcome; }
        catch (Exception error)
        {
            var uncertain = outcome with { Status = GmailDraftOperationStatus.Unknown, Failure = failure("outcome_unknown", null), RetainUntil = null };
            _uncertainOutcomes[receipt.Value.RequestId] = uncertain;
            logger().LogWarning("Gmail draft receipt persistence failed ({ErrorType}); retry protection remains pending.", error.GetType().Name);
            try { await Persist(uncertain).ConfigureAwait(true); }
            catch (Exception recoveryError)
            {
                logger().LogWarning("Gmail draft recovery persistence failed ({ErrorType}); the pending receipt remains protected.", recoveryError.GetType().Name);
            }
            return uncertain;
        }
    }
}
