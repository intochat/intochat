namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailFailureMapper
{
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
}
