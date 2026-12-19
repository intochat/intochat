using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailFailureMapper
{
    internal static readonly TimeSpan ReceiptLifetime = TimeSpan.FromHours(24);

    public static UnauthorizedAccessException MailboxRefused()
        => new("The selected Gmail connection is called only by a caller of its own brain.");

    public static GmailFailure Failure(string code, DateTimeOffset? retryAt = null) => new(code, code switch
    {
        "invalid_input" => "Check the request fields.",
        "connection_required" => "Connect the selected Gmail mailbox first.",
        "reconsent_required" => "Reconnect the selected mailbox with the required Gmail permissions.",
        "not_found" => "The item is not available to this caller. A missing receipt does not prove that no draft was created.",
        "rate_limited" => "The provider or connection is at its current work limit. Retry only when safe.",
        "preview_expired" => "This preview expired. Prepare a new preview before creating a draft.",
        "request_conflict" => "This request ID or preview is already bound to different draft work.",
        "outcome_unknown" => "The draft outcome cannot be confirmed durably. Do not automatically create another draft.",
        "budget_exhausted" => "The invocation has no remaining budget.",
        "cancelled_before_dispatch" => "The draft request was cancelled before dispatch.",
        _ => "Gmail is unavailable. Reads can be retried; check draft receipts before retrying a mutation.",
    }, [], retryAt);

    public static GmailFailure ProviderFailure(GoogleApiFailure failure) => Failure(failure.Kind switch
    {
        GoogleApiFailureKind.InvalidRequest => "invalid_input",
        GoogleApiFailureKind.ReconsentRequired or GoogleApiFailureKind.Forbidden => "reconsent_required",
        GoogleApiFailureKind.NotFound => "not_found",
        GoogleApiFailureKind.RateLimited => "rate_limited",
        _ => "provider_unavailable",
    }, failure.RetryAt);

    public static GmailDraftOperation FinalOutcome(
        TimeProvider clock, GmailDraftOperation pending, GmailDraftOperationStatus status,
        GmailFailure? fail, GmailDraftAccounting accounting, string? draftId = null)
    {
        var now = clock.GetUtcNow();
        return pending with
        {
            Status = status,
            Failure = fail,
            DraftId = draftId,
            Accounting = accounting,
            UpdatedAt = now,
            RetainUntil = status is GmailDraftOperationStatus.Completed or GmailDraftOperationStatus.Failed ? now + ReceiptLifetime : null,
        };
    }

    public static GmailDraftOperation BuildCompletedOperation(
        TimeProvider clock, GoogleDraftWriteResult result, GmailDraftOperation pending, GmailDraftAccounting accounting)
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
            GoogleWriteOutcome.Succeeded => FinalOutcome(clock, pending, GmailDraftOperationStatus.Completed, null, accounted, result.DraftId),
            GoogleWriteOutcome.Rejected => FinalOutcome(clock, pending, GmailDraftOperationStatus.Failed, ProviderFailure(result.Failure!), accounted),
            GoogleWriteOutcome.NotDispatched => FinalOutcome(clock, pending, GmailDraftOperationStatus.Failed,
                result.CancellationRequested ? Failure("cancelled_before_dispatch") : result.Failure is { } fail ? ProviderFailure(fail) : Failure("provider_unavailable"),
                accounted with { Status = GmailAccountingStatus.CancelledBeforeDispatch }),
            _ => FinalOutcome(clock, pending, GmailDraftOperationStatus.Unknown, Failure("outcome_unknown"), accounted),
        };
    }

    public static GmailDraftCreationResult? ValidatePreview(
        IGmailNeuronContext context, GmailCreateDraftRequest request, string caller, DateTimeOffset now, out GmailStoredPreview? preview)
    {
        var state = context.Snapshot;
        preview = state.DraftPreviews.FirstOrDefault(candidate => candidate.Value.PreviewId == request.PreviewId);
        if (preview is null || preview.CallerScope != caller) { return GmailDraftCreationResult.FromFailure(Failure("not_found")); }
        if (preview.RequestId is not null) { return GmailDraftCreationResult.FromFailure(Failure("request_conflict")); }
        if (preview.Value.ExpiresAt <= now) { return GmailDraftCreationResult.FromFailure(Failure("preview_expired")); }
        if (context.GrantFailure(true) is { } unavailable) { return GmailDraftCreationResult.FromFailure(unavailable); }
        return preview.GrantGeneration != state.GrantGeneration || preview.Mailbox != state.BoundMailbox
            ? GmailDraftCreationResult.FromFailure(Failure("request_conflict"))
            : null;
    }
}
