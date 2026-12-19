using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Limits;
using IntoChat.OS.Modules.Plugins;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed partial class GmailDraftsCoordinator(IGmailNeuronContext context)
{
    private const int MaximumDraftEntries = 100;
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ReceiptLifetime = TimeSpan.FromHours(24);
    private readonly Dictionary<string, GmailDraftOperation> _uncertainOutcomes = new(StringComparer.Ordinal);

    public async Task<GmailDraftPreviewResult> PreviewDraftAsync(GmailDraftRequest request, CancellationToken ct)
    {
        var caller = context.CallerScope;
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailDraftPreviewResult.FromFailure(invalid); }
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        if (context.GrantFailure(false) is { } unavailable) { return GmailDraftPreviewResult.FromFailure(unavailable); }

        var now = context.Clock.GetUtcNow();
        var state = context.Snapshot;
        var retained = state.DraftPreviews.Where(preview => preview.Value.ExpiresAt > now).ToArray();
        if (retained.Length >= MaximumDraftEntries)
        { return GmailDraftPreviewResult.FromFailure(GmailFailureMapper.Failure("rate_limited", retained.Min(static preview => preview.Value.ExpiresAt))); }

        var value = new GmailPreparedDraft(Guid.NewGuid().ToString("N"), [.. request.To], [.. request.Cc], [.. request.Bcc], request.Subject, request.Body, now + PreviewLifetime);
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, PluginsPascalJsonContext.Default.GmailDraftRequest)));
        var stored = new GmailStoredPreview(value, caller, state.BoundMailbox!, state.GrantGeneration, digest);
        ct.ThrowIfCancellationRequested();
        await context.SaveStateAsync(next => next.DraftPreviews = [.. retained, stored]).ConfigureAwait(true);
        return GmailDraftPreviewResult.FromValue(value);
    }

    public async Task<GmailDraftOperationResult> GetDraftOperationAsync(GmailDraftOperationRequest request, CancellationToken ct)
    {
        var caller = context.CallerScope;
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailDraftOperationResult.FromFailure(invalid); }
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        var operation = FindOperation(request.RequestId, context.Clock.GetUtcNow());
        return operation is not null && operation.CallerScope == caller
            ? GmailDraftOperationResult.FromValue(CurrentOutcome(operation))
            : GmailDraftOperationResult.FromFailure(GmailFailureMapper.Failure("not_found"));
    }

    public async Task<GmailDraftCreationResult> CreateDraftAsync(GmailCreateDraftRequest request, CancellationToken ct)
    {
        var caller = context.CallerScope;
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailDraftCreationResult.FromFailure(invalid); }
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        var now = context.Clock.GetUtcNow();
        if (!TryValidateCreateRequest(request, caller, now, out var preview, out var retained, out var immediateFailure))
        {
            return immediateFailure!;
        }

        var mime = await GmailDraftPayload.EncodeAsync(preview!.Value.To, preview.Value.Cc, preview.Value.Bcc, preview.Value.Subject, preview.Value.Body, ct).ConfigureAwait(true);
        using var trace = context.EnterGoogleTrace(await context.PayerAccountAsync().ConfigureAwait(true));
        var call = context.NewCallContext();
        var accounting = new GmailDraftAccounting(TraceContext.Current!.TraceId, call.InvocationId, GmailAccountingStatus.Pending);
        try
        {
            return await context.UseCredentialAsync((credential, cancellation) =>
                ExecuteCreateDraftAsync(credential, request, preview, retained!, caller, now, mime, call, accounting, cancellation), ct).ConfigureAwait(true);
        }
        catch (GmailCredentialException error) { return GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure(error.Code)); }
        catch (BudgetExhaustedException) { return GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("budget_exhausted")); }
    }

    private bool TryValidateCreateRequest(
        GmailCreateDraftRequest request, string caller, DateTimeOffset now,
        out GmailStoredPreview? preview, out GmailStoredOperation[]? retained, out GmailDraftCreationResult? failureResult)
    {
        preview = null;
        retained = null;
        failureResult = ValidateExistingOperation(request, caller, now) ?? ValidatePreview(request, caller, now, out preview);
        if (failureResult is not null) { return false; }

        retained = RetainedOperations(now);
        if (retained.Length >= MaximumDraftEntries)
        {
            failureResult = GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("rate_limited", retained.Min(static o => o.Value.RetainUntil)));
            return false;
        }
        return true;
    }

    private GmailDraftCreationResult? ValidateExistingOperation(GmailCreateDraftRequest request, string caller, DateTimeOffset now)
    {
        if (FindOperation(request.RequestId, now) is not { } existing) { return null; }
        return existing.CallerScope != caller
            ? GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("not_found"))
            : existing.Value.PreviewId == request.PreviewId
                ? GmailDraftCreationResult.FromValue(CurrentOutcome(existing))
                : GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("request_conflict"));
    }

    private GmailDraftCreationResult? ValidatePreview(GmailCreateDraftRequest request, string caller, DateTimeOffset now, out GmailStoredPreview? preview)
    {
        var state = context.Snapshot;
        preview = state.DraftPreviews.FirstOrDefault(candidate => candidate.Value.PreviewId == request.PreviewId);
        if (preview is null || preview.CallerScope != caller) { return GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("not_found")); }
        if (preview.RequestId is not null) { return GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("request_conflict")); }
        if (preview.Value.ExpiresAt <= now) { return GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("preview_expired")); }
        if (context.GrantFailure(true) is { } unavailable) { return GmailDraftCreationResult.FromFailure(unavailable); }
        return preview.GrantGeneration != state.GrantGeneration || preview.Mailbox != state.BoundMailbox
            ? GmailDraftCreationResult.FromFailure(GmailFailureMapper.Failure("request_conflict"))
            : null;
    }

    private async Task<GmailDraftCreationResult> ExecuteCreateDraftAsync(
        Credential credential, GmailCreateDraftRequest request, GmailStoredPreview preview, GmailStoredOperation[] retained,
        string caller, DateTimeOffset now, byte[] mime, GoogleCallContext call, GmailDraftAccounting accounting, CancellationToken cancellation)
    {
        if (context.GrantFailure(true) is { } changedGrant) { return GmailDraftCreationResult.FromFailure(changedGrant); }
        cancellation.ThrowIfCancellationRequested();
        var decisions = await AllowRecipientsAsync(preview.Value, cancellation).ConfigureAwait(true);
        var pending = new GmailDraftOperation(request.RequestId, preview.Value.PreviewId, preview.Mailbox, GmailDraftOperationStatus.Pending, null, null, now, now, null, accounting);
        var receipt = new GmailStoredOperation(pending, caller, preview.GrantGeneration, preview.Digest);
        await PersistPendingReceiptAsync(preview.Value.PreviewId, request.RequestId, retained, receipt, decisions).ConfigureAwait(true);
        if (cancellation.IsCancellationRequested)
        {
            await ReleaseAsync(decisions).ConfigureAwait(true);
            await PersistDraftOutcomeAsync(receipt, FinalOutcome(pending, GmailDraftOperationStatus.Failed, GmailFailureMapper.Failure("cancelled_before_dispatch"), accounting with { Status = GmailAccountingStatus.CancelledBeforeDispatch })).ConfigureAwait(true);
            cancellation.ThrowIfCancellationRequested();
        }

        return await DispatchCreateDraftAsync(credential.Value, mime, call, decisions, receipt, pending, accounting, cancellation).ConfigureAwait(true);
    }

    private async Task PersistPendingReceiptAsync(
        string previewId, string requestId, GmailStoredOperation[] retained, GmailStoredOperation receipt, IReadOnlyList<string> decisions)
    {
        try
        {
            await context.SaveStateAsync(next =>
            {
                next.DraftPreviews = [.. next.DraftPreviews.Select(c => c.Value.PreviewId == previewId ? c with { RequestId = requestId } : c)];
                next.DraftOperations = [.. retained, receipt];
            }).ConfigureAwait(true);
        }
        catch { await ReleaseAsync(decisions).ConfigureAwait(true); throw; }
    }

    private async Task<GmailDraftCreationResult> DispatchCreateDraftAsync(
        string accessToken, byte[] mime, GoogleCallContext call, IReadOnlyList<string> decisions,
        GmailStoredOperation receipt, GmailDraftOperation pending, GmailDraftAccounting accounting, CancellationToken cancellation)
    {
        GoogleDraftWriteResult result;
        try { result = await context.Api.CreateDraftAsync(accessToken, call, mime, cancellation).ConfigureAwait(true); }
        catch (BudgetExhaustedException)
        {
            await ReleaseAsync(decisions).ConfigureAwait(true);
            return GmailDraftCreationResult.FromValue(await PersistDraftOutcomeAsync(receipt, FinalOutcome(pending, GmailDraftOperationStatus.Failed, GmailFailureMapper.Failure("budget_exhausted"), accounting with { Status = GmailAccountingStatus.CancelledBeforeDispatch })).ConfigureAwait(true));
        }
        catch { await PersistDraftOutcomeAsync(receipt, FinalOutcome(pending, GmailDraftOperationStatus.Unknown, GmailFailureMapper.Failure("outcome_unknown"), accounting)).ConfigureAwait(true); throw; }

        if (result.Outcome is GoogleWriteOutcome.Rejected or GoogleWriteOutcome.NotDispatched) { await ReleaseAsync(decisions).ConfigureAwait(true); }
        var completed = BuildCompletedOperation(result, pending, accounting);
        var saved = await PersistDraftOutcomeAsync(receipt, completed).ConfigureAwait(true);
        if (result.CancellationRequested && result.Outcome != GoogleWriteOutcome.Succeeded) { throw new OperationCanceledException(cancellation); }
        return GmailDraftCreationResult.FromValue(saved);
    }

    private GmailDraftOperation BuildCompletedOperation(GoogleDraftWriteResult result, GmailDraftOperation pending, GmailDraftAccounting accounting)
    {
        var accounted = accounting with
        {
            Status = result.Accounting?.Status switch
            {
                ExternalAccountingStatus.Settled => GmailAccountingStatus.Settled,
                ExternalAccountingStatus.CancelledBeforeDispatch => GmailAccountingStatus.CancelledBeforeDispatch,
                _ => GmailAccountingStatus.Pending,
            }
        };
        return result.Outcome switch
        {
            GoogleWriteOutcome.Succeeded => FinalOutcome(pending, GmailDraftOperationStatus.Completed, null, accounted, result.DraftId),
            GoogleWriteOutcome.Rejected => FinalOutcome(pending, GmailDraftOperationStatus.Failed, GmailFailureMapper.ProviderFailure(result.Failure!), accounted),
            GoogleWriteOutcome.NotDispatched => FinalOutcome(pending, GmailDraftOperationStatus.Failed,
                result.CancellationRequested ? GmailFailureMapper.Failure("cancelled_before_dispatch") : result.Failure is { } fail ? GmailFailureMapper.ProviderFailure(fail) : GmailFailureMapper.Failure("provider_unavailable"),
                accounted with { Status = GmailAccountingStatus.CancelledBeforeDispatch }),
            _ => FinalOutcome(pending, GmailDraftOperationStatus.Unknown, GmailFailureMapper.Failure("outcome_unknown"), accounted),
        };
    }

    private async Task<IReadOnlyList<string>> AllowRecipientsAsync(GmailPreparedDraft prepared, CancellationToken ct)
    {
        var policyStore = context.Policies;
        var decisions = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (field, addresses) in new (string, IEnumerable<string>)[] { ("To", prepared.To), ("Cc", prepared.Cc), ("Bcc", prepared.Bcc) })
        {
            foreach (var address in addresses)
            {
                if (!seen.Add(address)) { continue; }
                var decision = await policyStore.Allow("gmail.draft.create", 1m, new Dictionary<string, string> { ["To"] = address, ["Field"] = field, ["Subject"] = prepared.Subject }, ct).ConfigureAwait(true);
                if (!decision.Allowed) { await ReleaseAsync(decisions).ConfigureAwait(true); PolicyGuard.Require(decision); }
                decisions.Add(decision.DecisionId);
            }
        }
        return decisions;
    }

    private async Task ReleaseAsync(IReadOnlyList<string> decisions)
    {
        foreach (var decision in decisions) { await context.Policies.Release(decision, CancellationToken.None).ConfigureAwait(true); }
    }

    private GmailStoredOperation[] RetainedOperations(DateTimeOffset now)
        => [.. context.Snapshot.DraftOperations.Where(operation => operation.Value.RetainUntil is null || operation.Value.RetainUntil > now)];

    private GmailStoredOperation? FindOperation(string requestId, DateTimeOffset now)
        => context.Snapshot.DraftOperations.FirstOrDefault(operation => operation.Value.RequestId == requestId && (operation.Value.RetainUntil is null || operation.Value.RetainUntil > now));

    private GmailDraftOperation CurrentOutcome(GmailStoredOperation operation)
        => _uncertainOutcomes.GetValueOrDefault(operation.Value.RequestId) ?? operation.Value;

    private GmailDraftOperation FinalOutcome(GmailDraftOperation pending, GmailDraftOperationStatus status, GmailFailure? fail, GmailDraftAccounting accounting, string? draftId = null)
    {
        var now = context.Clock.GetUtcNow();
        return pending with
        {
            Status = status, Failure = fail, DraftId = draftId, Accounting = accounting, UpdatedAt = now,
            RetainUntil = status is GmailDraftOperationStatus.Completed or GmailDraftOperationStatus.Failed ? now + ReceiptLifetime : null,
        };
    }

    private async Task<GmailDraftOperation> PersistDraftOutcomeAsync(GmailStoredOperation receipt, GmailDraftOperation outcome)
    {
        Task Persist(GmailDraftOperation value) => context.SaveStateAsync(next => next.DraftOperations = [.. next.DraftOperations.Select(op =>
            op.Value.RequestId == receipt.Value.RequestId ? op with { Value = value } : op)]);
        try { await Persist(outcome).ConfigureAwait(true); return outcome; }
        catch (Exception error)
        {
            var uncertain = outcome with { Status = GmailDraftOperationStatus.Unknown, Failure = GmailFailureMapper.Failure("outcome_unknown"), RetainUntil = null };
            _uncertainOutcomes[receipt.Value.RequestId] = uncertain;
            WarnDraftPersistenceFailed(context.Logger, error.GetType().Name);
            try { await Persist(uncertain).ConfigureAwait(true); }
            catch (Exception recoveryError) { WarnDraftRecoveryPersistenceFailed(context.Logger, recoveryError.GetType().Name); }
            return uncertain;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gmail draft receipt persistence failed ({ErrorType}); retry protection remains pending.")]
    private static partial void WarnDraftPersistenceFailed(ILogger logger, string errorType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gmail draft recovery persistence failed ({ErrorType}); the pending receipt remains protected.")]
    private static partial void WarnDraftRecoveryPersistenceFailed(ILogger logger, string errorType);
}
