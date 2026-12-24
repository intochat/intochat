using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace IntoChat.Modules.AI.Attachments;

internal static class AttachmentUploadHelper
{
    internal sealed record ParsedUpload(
        byte[] Bytes,
        string? FileName,
        string? MediaType,
        bool IsVoiceNote,
        bool ShouldTranscribe,
        int? DurationMs,
        ConversationId? ConversationId);

    internal static async Task<ParsedUpload> ReadUploadRequestAsync(HttpRequest request, CancellationToken ct)
    {
        var rawKind = request.Query["kind"].ToString();
        var rawTranscribe = request.Query["transcribe"].ToString();
        var rawDuration = request.Query["durationMs"].ToString();
        var rawConversation = request.Query["conversation"].ToString();

        byte[] bytes;
        string? fileName;
        string? mediaType;
        if (request.HasFormContentType)
        {
            var form = await ReadFormUploadAsync(request, rawKind, rawTranscribe, rawDuration, rawConversation, ct).ConfigureAwait(false);
            (bytes, fileName, mediaType, rawKind, rawTranscribe, rawDuration, rawConversation) = form;
        }
        else
        {
            bytes = await ReadBoundedAsync(request.Body, AttachmentValidator.MaxAttachmentBytes, ct).ConfigureAwait(false);
            fileName = request.Query["fileName"].ToString();
            mediaType = request.ContentType;
        }

        var isVoiceNote = string.Equals(rawKind, AttachmentValidator.KindVoiceNote, StringComparison.OrdinalIgnoreCase);
        var shouldTranscribe = isVoiceNote ? !string.Equals(rawTranscribe, "false", StringComparison.OrdinalIgnoreCase) : string.Equals(rawTranscribe, "true", StringComparison.OrdinalIgnoreCase);
        int? durationMs = null;
        if (!string.IsNullOrWhiteSpace(rawDuration))
        {
            if (!int.TryParse(rawDuration, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDuration)) { throw new AttachmentValidationException("durationMs must be an integer.", statusCode: 400); }
            durationMs = parsedDuration;
        }

        ConversationId? conversationId = !string.IsNullOrWhiteSpace(rawConversation) && ConversationId.TryParse(rawConversation, out var parsedConv) ? parsedConv : null;
        return new ParsedUpload(bytes, fileName, mediaType, isVoiceNote, shouldTranscribe, durationMs, conversationId);
    }

    private static async Task<(byte[] Bytes, string? FileName, string? MediaType, string Kind, string Transcribe, string Duration, string Conversation)> ReadFormUploadAsync(
        HttpRequest request,
        string rawKind,
        string rawTranscribe,
        string rawDuration,
        string rawConversation,
        CancellationToken ct)
    {
        var formOptions = new FormOptions { MultipartBodyLengthLimit = AttachmentEndpoints.MaxUploadRequestBytes, ValueCountLimit = 32 };
        var form = await request.ReadFormAsync(formOptions, ct).ConfigureAwait(false);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0)
        {
            throw new AttachmentValidationException("Attachment file payload is required.", statusCode: 400);
        }
        if (file.Length > AttachmentValidator.MaxAttachmentBytes)
        {
            throw new AttachmentValidationException($"Attachment exceeds the {AttachmentValidator.MaxAttachmentBytes / (1024 * 1024)} MiB size limit.", statusCode: 413);
        }

        if (string.IsNullOrWhiteSpace(rawKind) && form.TryGetValue("kind", out var formKind)) { rawKind = formKind.ToString(); }
        if (string.IsNullOrWhiteSpace(rawTranscribe) && form.TryGetValue("transcribe", out var formTrans)) { rawTranscribe = formTrans.ToString(); }
        if (string.IsNullOrWhiteSpace(rawDuration) && form.TryGetValue("durationMs", out var formDur)) { rawDuration = formDur.ToString(); }
        if (string.IsNullOrWhiteSpace(rawConversation) && form.TryGetValue("conversation", out var formConv)) { rawConversation = formConv.ToString(); }

        await using var stream = file.OpenReadStream();
        var bytes = await ReadBoundedAsync(stream, AttachmentValidator.MaxAttachmentBytes, ct).ConfigureAwait(false);
        return (bytes, file.FileName, file.ContentType, rawKind, rawTranscribe, rawDuration, rawConversation);
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new AttachmentValidationException($"Attachment exceeds the {maxBytes / (1024 * 1024)} MiB size limit.", statusCode: 413);
            }
            ms.Write(buffer, 0, read);
        }
        return total == 0 ? throw new AttachmentValidationException("Attachment payload must not be empty.", statusCode: 400) : ms.ToArray();
    }

    internal static IResult FileResultWithSecurityHeaders(HttpContext http, byte[] bytes, string kind, string fileName, string mediaType)
    {
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        http.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        http.Response.Headers.CacheControl = "private, max-age=3600";

        var inline = kind is AttachmentValidator.KindImage or AttachmentValidator.KindVoiceNote;
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(fileName);
        http.Response.Headers.ContentDisposition = disposition.ToString();
        return Results.File(bytes, mediaType);
    }
}
