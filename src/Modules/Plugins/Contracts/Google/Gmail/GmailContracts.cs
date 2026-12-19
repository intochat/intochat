using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Google.Gmail;

[DigitalBrain.Contracts.NeuronAlias("gmail"), DigitalBrain.Contracts.DefaultNeuronType("gmail")]
public interface IGmail : IToolSource
{
    Task<GmailInboxResult> ReadInbox(GmailInboxRequest request, CancellationToken ct = default);
    Task<GmailMessageResult> ReadMessage(GmailMessageRequest request, CancellationToken ct = default);
    Task<GmailDraftPreviewResult> PreviewDraft(GmailDraftRequest request, CancellationToken ct = default);
    Task<GmailDraftCreationResult> CreateDraft(GmailCreateDraftRequest request, CancellationToken ct = default);
    Task<GmailDraftOperationResult> GetDraftOperation(GmailDraftOperationRequest request, CancellationToken ct = default);
}

[GenerateSerializer, Alias("gmail.watch-push")]
public sealed record GmailWatchPush([property: Id(0)] string HistoryId, [property: Id(1)] string EmailAddress);

[DigitalBrain.Signal("gmail.mail-received")]
public sealed record MailReceived(string EmailAddress, string HistoryId) : DigitalBrain.Signal;

[GenerateSerializer, Alias("db.gmail.draft-preview")]
public sealed record GmailDraftPreview(
    [property: Id(0)] string PreviewId,
    [property: Id(1)] string ToolSchemaHash,
    [property: Id(2)] string[] To,
    [property: Id(3)] string[] Cc,
    [property: Id(4)] string[] Bcc,
    [property: Id(5)] string Subject,
    [property: Id(6)] string Body,
    [property: Id(7)] DateTimeOffset ExpiresAt,
    [property: Id(8)] string? DraftId = null);

[GenerateSerializer, Alias("gmail.inbox-request")]
public sealed record GmailInboxRequest(
    [property: Id(0)] int PageSize = 25,
    [property: Id(1)] string? PageToken = null);

[GenerateSerializer, Alias("gmail.message-request")]
public sealed record GmailMessageRequest([property: Id(0)] string MessageId);

[GenerateSerializer, Alias("gmail.draft-request")]
public sealed record GmailDraftRequest(
    [property: Id(0)] string[] To,
    [property: Id(1)] string[] Cc,
    [property: Id(2)] string[] Bcc,
    [property: Id(3)] string Subject,
    [property: Id(4)] string Body);

[GenerateSerializer, Alias("gmail.create-draft-request")]
public sealed record GmailCreateDraftRequest(
    [property: Id(0)] string PreviewId,
    [property: Id(1)] string RequestId);

[GenerateSerializer, Alias("gmail.draft-operation-request")]
public sealed record GmailDraftOperationRequest([property: Id(0)] string RequestId);

[GenerateSerializer, Alias("gmail.field-issue")]
public sealed record GmailFieldIssue([property: Id(0)] string Path, [property: Id(1)] string Code, [property: Id(2)] string Message);

[GenerateSerializer, Alias("gmail.failure")]
public sealed record GmailFailure(
    [property: Id(0)] string Code,
    [property: Id(1)] string Message,
    [property: Id(2)] GmailFieldIssue[] Violations,
    [property: Id(3)] DateTimeOffset? RetryAt = null);

[GenerateSerializer, Alias("gmail.message-summary")]
public sealed record GmailMessageSummary(
    [property: Id(0)] string MessageId,
    [property: Id(1)] string ThreadId,
    [property: Id(2)] string? From,
    [property: Id(3)] string? Subject,
    [property: Id(4)] DateTimeOffset? ReceivedAt,
    [property: Id(5)] string Snippet,
    [property: Id(6)] bool Unread);

[GenerateSerializer, Alias("gmail.inbox-page")]
public sealed record GmailInboxPage(
    [property: Id(0)] GmailMessageSummary[] Messages,
    [property: Id(1)] string? NextPageToken,
    [property: Id(2)] string[] MissingMessageIds);

[GenerateSerializer, Alias("gmail.body-omission")]
public sealed record GmailBodyOmission([property: Id(0)] string PartId, [property: Id(1)] string? MediaType, [property: Id(2)] string Reason);

[GenerateSerializer, Alias("gmail.message")]
public sealed record GmailMessage(
    [property: Id(0)] GmailMessageSummary Summary,
    [property: Id(1)] string[] To,
    [property: Id(2)] string[] Cc,
    [property: Id(3)] string? TextBody,
    [property: Id(4)] string? HtmlBody,
    [property: Id(5)] bool BodyTruncated,
    [property: Id(6)] GmailBodyOmission[] BodyOmissions,
    [property: Id(7)] bool HasAttachments);

[GenerateSerializer, Alias("gmail.prepared-draft")]
public sealed record GmailPreparedDraft(
    [property: Id(0)] string PreviewId,
    [property: Id(1)] string[] To,
    [property: Id(2)] string[] Cc,
    [property: Id(3)] string[] Bcc,
    [property: Id(4)] string Subject,
    [property: Id(5)] string Body,
    [property: Id(6)] DateTimeOffset ExpiresAt);

public enum GmailDraftOperationStatus { Pending = 0, Completed = 1, Failed = 2, Unknown = 3 }

public enum GmailAccountingStatus { Pending = 0, Settled = 1, CancelledBeforeDispatch = 2 }

[GenerateSerializer, Alias("gmail.draft-accounting")]
public sealed record GmailDraftAccounting(
    [property: Id(0)] string TraceId,
    [property: Id(1)] string InvocationId,
    [property: Id(2)] GmailAccountingStatus Status);

[GenerateSerializer, Alias("gmail.draft-operation")]
public sealed record GmailDraftOperation(
    [property: Id(0)] string RequestId,
    [property: Id(1)] string PreviewId,
    [property: Id(2)] string Mailbox,
    [property: Id(3)] GmailDraftOperationStatus Status,
    [property: Id(4)] string? DraftId,
    [property: Id(5)] GmailFailure? Failure,
    [property: Id(6)] DateTimeOffset CreatedAt,
    [property: Id(7)] DateTimeOffset UpdatedAt,
    [property: Id(8)] DateTimeOffset? RetainUntil,
    [property: Id(9)] GmailDraftAccounting? Accounting = null);

[GenerateSerializer, Alias("gmail.inbox-result")]
public sealed record GmailInboxResult
{
    public GmailInboxResult(GmailInboxPage? value, GmailFailure? failure)
    {
        if ((value is null) == (failure is null)) { throw new ArgumentException("Exactly one value or failure is required."); }
        Value = value;
        Failure = failure;
    }

    [Id(0)] public GmailInboxPage? Value { get; }
    [Id(1)] public GmailFailure? Failure { get; }
    public static GmailInboxResult FromValue(GmailInboxPage value) => new(value, null);
    public static GmailInboxResult FromFailure(GmailFailure failure) => new(null, failure);
}

[GenerateSerializer, Alias("gmail.message-result")]
public sealed record GmailMessageResult
{
    public GmailMessageResult(GmailMessage? value, GmailFailure? failure)
    {
        if ((value is null) == (failure is null)) { throw new ArgumentException("Exactly one value or failure is required."); }
        Value = value;
        Failure = failure;
    }

    [Id(0)] public GmailMessage? Value { get; }
    [Id(1)] public GmailFailure? Failure { get; }
    public static GmailMessageResult FromValue(GmailMessage value) => new(value, null);
    public static GmailMessageResult FromFailure(GmailFailure failure) => new(null, failure);
}

[GenerateSerializer, Alias("gmail.draft-preview-result")]
public sealed record GmailDraftPreviewResult
{
    public GmailDraftPreviewResult(GmailPreparedDraft? value, GmailFailure? failure)
    {
        if ((value is null) == (failure is null)) { throw new ArgumentException("Exactly one value or failure is required."); }
        Value = value;
        Failure = failure;
    }

    [Id(0)] public GmailPreparedDraft? Value { get; }
    [Id(1)] public GmailFailure? Failure { get; }
    public static GmailDraftPreviewResult FromValue(GmailPreparedDraft value) => new(value, null);
    public static GmailDraftPreviewResult FromFailure(GmailFailure failure) => new(null, failure);
}

[GenerateSerializer, Alias("gmail.draft-creation-result")]
public sealed record GmailDraftCreationResult
{
    public GmailDraftCreationResult(GmailDraftOperation? value, GmailFailure? failure)
    {
        if ((value is null) == (failure is null)) { throw new ArgumentException("Exactly one value or failure is required."); }
        Value = value;
        Failure = failure;
    }

    [Id(0)] public GmailDraftOperation? Value { get; }
    [Id(1)] public GmailFailure? Failure { get; }
    public static GmailDraftCreationResult FromValue(GmailDraftOperation value) => new(value, null);
    public static GmailDraftCreationResult FromFailure(GmailFailure failure) => new(null, failure);
}

[GenerateSerializer, Alias("gmail.draft-operation-result")]
public sealed record GmailDraftOperationResult
{
    public GmailDraftOperationResult(GmailDraftOperation? value, GmailFailure? failure)
    {
        if ((value is null) == (failure is null)) { throw new ArgumentException("Exactly one value or failure is required."); }
        Value = value;
        Failure = failure;
    }

    [Id(0)] public GmailDraftOperation? Value { get; }
    [Id(1)] public GmailFailure? Failure { get; }
    public static GmailDraftOperationResult FromValue(GmailDraftOperation value) => new(value, null);
    public static GmailDraftOperationResult FromFailure(GmailFailure failure) => new(null, failure);
}
