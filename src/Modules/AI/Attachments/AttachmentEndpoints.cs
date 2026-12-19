using System.Security.Cryptography;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Attachments;

internal static partial class AttachmentEndpoints
{
    internal const long MaxUploadRequestBytes = AttachmentValidator.MaxSqliteAttachmentBytes + 64 * 1024;
    internal const int ChunkSizeBytes = 8 * 1024 * 1024;
    internal const int MaxChunkBytes = 16 * 1024 * 1024;

    internal sealed partial record ChunkedInitRequest(string FileName, string? MediaType, long TotalBytes, string? Conversation);
    internal sealed partial record ChunkedInitResponse(string UploadId, int ChunkSizeBytes);
    internal sealed partial record ChunkedProgressResponse(long UploadedBytes);

    internal static Caller? StampedCaller(HttpContext http) => http.RequestServices.GetService<ICallerAmbient>()?.Current;

    internal static DigitalBrain.BrainId? OwnerCaller(HttpContext http)
        => StampedCaller(http) is { } caller
            && caller.IsPersonInPerson(caller.Brain)
            && !GuestSurface.Is(caller)
            && BrainScope.IsValidId(caller.Brain.Value)
                ? caller.Brain
                : null;

    public static async Task<IResult> UploadAsync(
        HttpContext http,
        FileAttachmentStore store,
        IAttachmentVoiceTranscriber? voiceTranscriber,
        ISecretRedactor? redactor,
        CancellationToken ct,
        ILogger<FileAttachmentStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(store);
        if (StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        AttachmentUploadHelper.ParsedUpload parsed;
        try { parsed = await AttachmentUploadHelper.ReadUploadRequestAsync(http.Request, ct).ConfigureAwait(false); }
        catch (AttachmentValidationException error) { return Results.Problem(error.Message, statusCode: error.StatusCode); }
        catch (InvalidDataException error)
        {
            var isTooLarge = error.Message.Contains("limit", StringComparison.OrdinalIgnoreCase) || error.Message.Contains("exceeded", StringComparison.OrdinalIgnoreCase);
            return Results.Problem(error.Message, statusCode: isTooLarge ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest);
        }

        ValidatedAttachment validated;
        try { validated = AttachmentValidator.ValidateUpload(parsed.FileName, parsed.MediaType, parsed.Bytes, parsed.IsVoiceNote, parsed.DurationMs); }
        catch (AttachmentValidationException error) { return Results.Problem(error.Message, statusCode: error.StatusCode); }

        var (redactedTranscript, errorResult) = await TryRedactTranscriptAsync(caller.Brain.Value, validated, parsed, voiceTranscriber, redactor, logger, ct).ConfigureAwait(false);
        if (errorResult is not null) { return errorResult; }

        var saved = await store.SaveAsync(caller.Brain, parsed.ConversationId, validated, parsed.Bytes, redactedTranscript, ct).ConfigureAwait(false);
        return Results.Json(saved, AttachmentJsonContext.Default.AttachmentRef);
    }

    private static async Task<(string? Transcript, IResult? Error)> TryRedactTranscriptAsync(
        string brain,
        ValidatedAttachment validated,
        AttachmentUploadHelper.ParsedUpload parsed,
        IAttachmentVoiceTranscriber? voiceTranscriber,
        ISecretRedactor? redactor,
        ILogger? logger,
        CancellationToken ct)
    {
        if (!string.Equals(validated.Kind, AttachmentValidator.KindVoiceNote, StringComparison.Ordinal) || !parsed.ShouldTranscribe || voiceTranscriber is null)
        {
            return (null, null);
        }

        string? rawTranscript;
        try
        {
            rawTranscript = await voiceTranscriber.TranscribeAsync(brain, validated, parsed.Bytes, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnVoiceNoteTranscriptionFailed(logger ?? NullLogger.Instance, error);
            return (null, null);
        }

        if (string.IsNullOrWhiteSpace(rawTranscript)) { return (null, null); }
        if (redactor is null)
        {
            return (null, Results.Problem("Secret redactor is unavailable; voice-note transcript cannot be stored safely.", statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        var redacted = await redactor.Redact(rawTranscript.Trim(), ct).ConfigureAwait(false);
        return redacted is null
            ? (null, null)
            : (redacted.Length > AttachmentValidator.MaxTranscriptChars ? redacted[..AttachmentValidator.MaxTranscriptChars] : redacted, null);
    }

    public static async Task<IResult> DownloadAsync(HttpContext http, string id, FileAttachmentStore store, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(store);
        if (StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (!AttachmentValidator.IsValidAttachmentId(id)) { return Results.Problem("Invalid attachment id.", statusCode: StatusCodes.Status400BadRequest); }

        var stored = await store.TryReadAsync(caller.Brain, id, ct).ConfigureAwait(false);
        return stored is null
            ? Results.NotFound()
            : AttachmentUploadHelper.FileResultWithSecurityHeaders(http, stored.Bytes, stored.Metadata.Kind, stored.Metadata.FileName, stored.Metadata.MediaType);
    }

    public static async Task<IResult> DownloadSharedBlobAsync(HttpContext http, string blobId, SharedAttachmentRelay sharedRelay, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(sharedRelay);
        if (StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (!sharedRelay.IsAvailable) { return Results.NotFound(); }

        var reference = BuildSharedBlobReference(http.Request.Query, blobId);
        try
        {
            using var callerScope = http.RequestServices.GetService<EdgeAuthority>()?.Enter(caller);
            var (materialized, plaintext) = await sharedRelay.DownloadAndUnsealAsync(caller.Brain, reference, persistToLocalStore: false, ct: ct).ConfigureAwait(false);
            return AttachmentUploadHelper.FileResultWithSecurityHeaders(http, plaintext, materialized.Kind, materialized.FileName, materialized.MediaType);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or CryptographicException)
        {
            return Results.NotFound();
        }
        catch (AttachmentValidationException error)
        {
            return Results.Problem(error.Message, statusCode: error.StatusCode);
        }
    }

    private static AttachmentRef BuildSharedBlobReference(IQueryCollection query, string blobId)
    {
        var kind = query["kind"].ToString().Trim();
        var sha = query["contentSha256"].ToString().Trim();
        return new AttachmentRef(
            Id: Guid.NewGuid().ToString("N"),
            Kind: string.IsNullOrWhiteSpace(kind) ? AttachmentValidator.KindFile : kind,
            FileName: query["fileName"].ToString().Trim(),
            MediaType: query["mediaType"].ToString().Trim(),
            SizeBytes: 1,
            Url: $"/ai/attachments/blob/{blobId}",
            Sha256: string.IsNullOrWhiteSpace(sha) ? null : sha,
            BlobId: blobId,
            BlobSha256: query["sha256"].ToString().Trim(),
            SenderBrainId: query["sender"].ToString().Trim());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Auto-transcribing uploaded voice-note clip failed.")]
    private static partial void WarnVoiceNoteTranscriptionFailed(ILogger logger, Exception exception);
}
