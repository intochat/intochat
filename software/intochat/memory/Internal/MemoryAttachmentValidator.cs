using System.Text;

namespace IntoChat.Software.Memory.Internal;

internal sealed record AttachmentValidationResult(
    bool IsValid,
    string? MediaType,
    string? ErrorMessage)
{
    public static AttachmentValidationResult Valid(string mediaType) => new(true, mediaType, null);

    public static AttachmentValidationResult Invalid(string message) => new(false, null, message);
}

/// <summary>
/// Validates uploaded meeting history archives (<c>.ics</c> iCalendar files and <c>.sqlite</c> archives)
/// enforcing size limits, strict UTF-8 decoding + <c>BEGIN:VCALENDAR</c> header checks for <c>text/calendar</c>,
/// and the 16-byte SQLite3 magic header for <c>application/vnd.sqlite3</c>.
/// </summary>
internal static class MemoryAttachmentValidator
{
    public const string CalendarMediaType = "text/calendar";
    public const string SqliteMediaType = "application/vnd.sqlite3";

    public const long MaxCalendarBytes = 25 * 1024 * 1024;
    public const long MaxSqliteBytes = 256 * 1024 * 1024;

    private static ReadOnlySpan<byte> SqliteMagicHeader => "SQLite format 3\0"u8;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static bool IsAllowedMediaType(string? mediaType)
        => string.Equals(mediaType, CalendarMediaType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, SqliteMediaType, StringComparison.OrdinalIgnoreCase);

    public static string? InferMediaTypeFromFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var ext = Path.GetExtension(fileName.Trim());
        return ext.ToLowerInvariant() switch
        {
            ".ics" or ".ical" => CalendarMediaType,
            ".sqlite" or ".sqlite3" or ".db" => SqliteMediaType,
            _ => null,
        };
    }

    public static AttachmentValidationResult Validate(string fileName, ReadOnlySpan<byte> content, string? declaredMediaType = null)
    {
        if (content.IsEmpty)
        {
            return AttachmentValidationResult.Invalid(
                $"'{fileName}' is empty. Upload a valid .ics calendar export (starting with BEGIN:VCALENDAR), calendar.sqlite, or plaud.sqlite archive.");
        }

        var mediaType = !string.IsNullOrWhiteSpace(declaredMediaType)
            ? declaredMediaType.Trim().ToLowerInvariant()
            : InferMediaTypeFromFileName(fileName);

        if (string.Equals(mediaType, CalendarMediaType, StringComparison.OrdinalIgnoreCase))
        {
            return ValidateIcs(fileName, content);
        }

        if (string.Equals(mediaType, SqliteMediaType, StringComparison.OrdinalIgnoreCase))
        {
            return ValidateSqlite(fileName, content);
        }

        return AttachmentValidationResult.Invalid(
            $"Unsupported file format for '{fileName}'. Supported meeting history formats are .ics (text/calendar), calendar.sqlite, and plaud.sqlite.");
    }

    public static AttachmentValidationResult ValidateIcs(string fileName, ReadOnlySpan<byte> content)
    {
        if (content.Length > MaxCalendarBytes)
        {
            return AttachmentValidationResult.Invalid(
                $"'{fileName}' exceeds the maximum .ics file size ({MaxCalendarBytes / (1024 * 1024)} MB).");
        }

        string text;
        try
        {
            var payload = content;
            if (payload.Length >= 3 && payload[0] == 0xEF && payload[1] == 0xBB && payload[2] == 0xBF)
            {
                payload = payload[3..];
            }

            text = StrictUtf8.GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            return AttachmentValidationResult.Invalid(
                $"'{fileName}' is not valid UTF-8. Export your calendar as a UTF-8 .ics file starting with BEGIN:VCALENDAR.");
        }

        var trimmed = text.AsSpan().TrimStart();
        if (!trimmed.StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
        {
            return AttachmentValidationResult.Invalid(
                $"'{fileName}' is not a valid iCalendar (.ics) file: missing required BEGIN:VCALENDAR header.");
        }

        return AttachmentValidationResult.Valid(CalendarMediaType);
    }

    public static AttachmentValidationResult ValidateSqlite(string fileName, ReadOnlySpan<byte> content)
    {
        if (content.Length > MaxSqliteBytes)
        {
            return AttachmentValidationResult.Invalid(
                $"'{fileName}' exceeds the maximum SQLite archive size ({MaxSqliteBytes / (1024 * 1024)} MB).");
        }

        if (content.Length < SqliteMagicHeader.Length || !content[..SqliteMagicHeader.Length].SequenceEqual(SqliteMagicHeader))
        {
            return AttachmentValidationResult.Invalid(
                $"'{fileName}' is not a valid SQLite 3 database (missing SQLite format 3 header). Expected calendar.sqlite or plaud.sqlite.");
        }

        return AttachmentValidationResult.Valid(SqliteMediaType);
    }
}
