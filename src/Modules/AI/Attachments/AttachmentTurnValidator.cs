using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Attachments;

internal static partial class AttachmentValidator
{
    public static void ValidateTurnAttachments(AttachmentRef[]? attachments)
    {
        if (attachments is not { Length: > 0 }) { return; }
        if (attachments.Length > MaxAttachmentsPerTurn)
        {
            throw new ArgumentException($"At most {MaxAttachmentsPerTurn} attachments may be sent per turn.", nameof(attachments));
        }

        long totalBytes = 0;
        long totalNonSqliteBytes = 0;
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in attachments)
        {
            ValidateTurnItem(item, seenIds, ref totalBytes, ref totalNonSqliteBytes);
        }
    }

    private static void ValidateTurnItem(AttachmentRef? item, HashSet<string> seenIds, ref long totalBytes, ref long totalNonSqliteBytes)
    {
        if (item is null) { throw new ArgumentException("Attachment entries must not be null.", "attachments"); }
        if (!IsValidAttachmentId(item.Id)) { throw new ArgumentException($"Attachment id '{item.Id}' is invalid.", "attachments"); }
        if (!seenIds.Add(item.Id)) { throw new ArgumentException($"Duplicate attachment id '{item.Id}' in turn.", "attachments"); }
        _ = SanitizeFileName(item.FileName);

        var normalizedMime = NormalizeMediaType(item.MediaType);
        if (!TryGetAllowedType(normalizedMime, out var expectedKind, out _)) { throw new ArgumentException($"Unsupported attachment media type '{item.MediaType}'.", "attachments"); }
        if (item.Kind is not (KindImage or KindFile or KindVoiceNote) || !string.Equals(item.Kind, expectedKind, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Attachment kind '{item.Kind}' does not match media type '{item.MediaType}'.", "attachments");
        }

        var maxForKind = MaxBytesForKind(expectedKind, normalizedMime);
        if (item.SizeBytes <= 0 || item.SizeBytes > maxForKind) { throw new ArgumentException($"Attachment size must be between 1 byte and {maxForKind} bytes.", "attachments"); }
        AccumulateAndCheckTurnBudgets(item, normalizedMime, ref totalBytes, ref totalNonSqliteBytes);
    }

    private static void AccumulateAndCheckTurnBudgets(AttachmentRef item, string normalizedMime, ref long totalBytes, ref long totalNonSqliteBytes)
    {
        totalBytes += item.SizeBytes;
        if (!IsSqliteMediaType(normalizedMime))
        {
            totalNonSqliteBytes += item.SizeBytes;
            if (totalNonSqliteBytes > MaxTotalNonSqliteTurnBytes)
            {
                throw new ArgumentException($"Combined attachments exceed the {MaxTotalNonSqliteTurnBytes / (1024 * 1024)} MiB per-turn limit.", "attachments");
            }
        }

        if (totalBytes > MaxTotalTurnAttachmentBytes) { throw new ArgumentException($"Combined attachments exceed the {MaxTotalTurnAttachmentBytes / (1024 * 1024)} MiB per-turn limit.", "attachments"); }
        if (item.DurationMs is < 0 or > MaxVoiceNoteDurationMs) { throw new ArgumentException($"Voice-note duration must be between 0 and {MaxVoiceNoteDurationMs} ms.", "attachments"); }
        if (item.Transcript is { Length: > MaxTranscriptChars }) { throw new ArgumentException($"Voice-note transcript exceeds {MaxTranscriptChars} characters.", "attachments"); }
    }

    private static bool TryGetAllowedType(string mediaType, out string kind, out string[] extensions)
    {
        switch (mediaType)
        {
            case "image/png": kind = KindImage; extensions = [".png"]; return true;
            case "image/jpeg": kind = KindImage; extensions = [".jpg", ".jpeg"]; return true;
            case "image/gif": kind = KindImage; extensions = [".gif"]; return true;
            case "image/webp": kind = KindImage; extensions = [".webp"]; return true;
            case "audio/wav": kind = KindVoiceNote; extensions = [".wav"]; return true;
            case "audio/ogg": kind = KindVoiceNote; extensions = [".ogg", ".oga", ".opus"]; return true;
            case "audio/opus": kind = KindVoiceNote; extensions = [".opus", ".ogg"]; return true;
            case "audio/mpeg": kind = KindVoiceNote; extensions = [".mp3"]; return true;
            case "audio/webm": kind = KindVoiceNote; extensions = [".webm"]; return true;
            case "audio/mp4": kind = KindVoiceNote; extensions = [".m4a", ".mp4"]; return true;
            case "application/pdf": kind = KindFile; extensions = [".pdf"]; return true;
            case "text/plain": kind = KindFile; extensions = PlainTextSourceExtensions; return true;
            case "text/markdown": kind = KindFile; extensions = [".md", ".markdown", ".mdx"]; return true;
            case "text/csv": kind = KindFile; extensions = [".csv", ".tsv"]; return true;
            case "application/json": kind = KindFile; extensions = [".json", ".jsonl", ".arb"]; return true;
            case "application/x-yaml" or "text/yaml": kind = KindFile; extensions = [".yaml", ".yml"]; return true;
            case SqliteMediaType: kind = KindFile; extensions = [".sqlite", ".sqlite3", ".db"]; return true;
            default: kind = string.Empty; extensions = []; return false;
        }
    }
}
