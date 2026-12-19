using System.Globalization;
using IntoChat.OS.Host.Primitives;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace IntoChat.OS.Modules.AI.Attachments;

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

        var (bytes, fileName, mediaType) = request.HasFormContentType
            ? await ReadFormUploadAsync(request, v => rawKind = v, v => rawTranscribe = v, v => rawDuration = v, v => rawConversation = v,
                () => (rawKind, rawTranscribe, rawDuration, rawConversation), ct).ConfigureAwait(false)
            : (await ReadBoundedAsync(request.Body, AttachmentValidator.MaxAttachmentBytes, ct).ConfigureAwait(false),
                request.Query["fileName"].ToString(), request.ContentType);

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

    private static async Task<(byte[] Bytes, string? FileName, string? MediaType)> ReadFormUploadAsync(
        HttpRequest request,
        Action<string> setKind,
        Action<string> setTranscribe,
        Action<string> setDuration,
        Action<string> setConversation,
        Func<(string Kind, string Transcribe, string Duration, string Conversation)> readRaw,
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

        var raw = readRaw();
        if (string.IsNullOrWhiteSpace(raw.Kind) && form.TryGetValue("kind", out var formKind)) { setKind(formKind.ToString()); }
        if (string.IsNullOrWhiteSpace(raw.Transcribe) && form.TryGetValue("transcribe", out var formTrans)) { setTranscribe(formTrans.ToString()); }
        if (string.IsNullOrWhiteSpace(raw.Duration) && form.TryGetValue("durationMs", out var formDur)) { setDuration(formDur.ToString()); }
        if (string.IsNullOrWhiteSpace(raw.Conversation) && form.TryGetValue("conversation", out var formConv)) { setConversation(formConv.ToString()); }

        await using var stream = file.OpenReadStream();
        var bytes = await ReadBoundedAsync(stream, AttachmentValidator.MaxAttachmentBytes, ct).ConfigureAwait(false);
        return (bytes, file.FileName, file.ContentType);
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
