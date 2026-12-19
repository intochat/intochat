using IntoChat.OS.Modules.Flutter.Conversations;
using MimeKit;

namespace IntoChat.OS.Modules.AI.Attachments;

internal sealed record ValidatedAttachment(
    string Kind,
    string FileName,
    string MediaType,
    long SizeBytes,
    string Sha256,
    int? DurationMs);

internal sealed class AttachmentValidationException(string message, int statusCode = 400) : ArgumentException(message)
{
    public int StatusCode { get; } = statusCode;
}

internal static partial class AttachmentValidator
{
    public const int MaxAudioAttachmentBytes = 10 * 1024 * 1024;
    public const int MaxFileAttachmentBytes = 25 * 1024 * 1024;
    public const int MaxSqliteAttachmentBytes = 512 * 1024 * 1024;
    public const int MaxAttachmentBytes = MaxSqliteAttachmentBytes;
    public const int MaxAttachmentsPerTurn = 6;
    public const long MaxTotalNonSqliteTurnBytes = 50L * 1024 * 1024;
    public const long MaxTotalTurnAttachmentBytes = 600L * 1024 * 1024;
    public const int MaxVoiceNoteDurationMs = 5 * 60 * 1000;
    public const int MaxFileNameLength = 160;
    public const int MaxTranscriptChars = 32_000;
    public const string SqliteMediaType = "application/vnd.sqlite3";
    public const string KindImage = "image";
    public const string KindFile = "file";
    public const string KindVoiceNote = "voice-note";

    public readonly record struct AttachmentDescriptor(string Kind, string MediaType, long SizeBytes)
    {
        public bool IsSqlite => IsSqliteMediaType(MediaType);

        public int MaxAllowedBytes => string.Equals(Kind, KindVoiceNote, StringComparison.Ordinal)
            ? MaxAudioAttachmentBytes
            : IsSqlite ? MaxSqliteAttachmentBytes : MaxFileAttachmentBytes;

        public void EnsureValidStoredSize(string attachmentId)
        {
            if (SizeBytes <= 0 || SizeBytes > MaxAllowedBytes)
            {
                throw new ArgumentException(
                    $"Stored attachment '{attachmentId}' ({SizeBytes} bytes) exceeds the {MaxAllowedBytes} byte limit for '{MediaType}'.",
                    "attachments");
            }
        }
    }

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".so", ".dylib", ".bat", ".cmd", ".ps1", ".psm1", ".sh", ".bash", ".zsh",
        ".js", ".mjs", ".cjs", ".vbs", ".vbe", ".wsf", ".wsh", ".msi", ".msp", ".com", ".scr",
        ".pif", ".jar", ".class", ".html", ".htm", ".xhtml", ".svg", ".svgz", ".xml", ".xsl",
        ".php", ".hta", ".reg", ".lnk", ".app", ".dmg", ".pkg", ".deb", ".rpm",
    };

    private static readonly HashSet<string> BlockedMediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/x-msdownload", "application/x-dosexec", "application/x-executable",
        "application/x-sh", "application/x-csh", "application/x-bat", "application/x-msi",
        "application/javascript", "text/javascript", "application/ecmascript",
        "text/html", "application/xhtml+xml", "image/svg+xml", "application/xml", "text/xml",
    };

    private static readonly string[] PlainTextSourceExtensions =
    [
        ".txt", ".log", ".cs", ".dart", ".ts", ".tsx", ".py", ".rb", ".go", ".rs",
        ".java", ".kt", ".swift", ".c", ".h", ".cpp", ".hpp", ".sql", ".yaml", ".yml",
        ".toml", ".ini", ".cfg", ".env", ".gitignore", ".editorconfig", ".feature", ".proto",
    ];

    public static int MaxBytesForKind(string kind, string mediaType)
        => new AttachmentDescriptor(kind, mediaType, 0).MaxAllowedBytes;

    public static bool IsSqliteMediaType(string? rawMediaType)
        => NormalizeMediaType(rawMediaType) == SqliteMediaType;

    public static bool IsInlineUtf8MediaType(string? rawMediaType)
        => NormalizeMediaType(rawMediaType) is "text/plain" or "text/markdown" or "text/csv" or "application/json" or "application/x-yaml" or "text/yaml";

    public static bool IsValidAttachmentId(string? id)
        => !string.IsNullOrEmpty(id)
            && id.Length is >= 16 and <= 64
            && id.All(static ch => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_');

    public static string SanitizeFileName(string? rawFileName)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            throw new AttachmentValidationException("Attachment filename is required.");
        }

        var trimmed = rawFileName.Trim();
        if (trimmed.Length > MaxFileNameLength
            || trimmed.IndexOfAny(['/', '\\', '\0', '"', ';']) >= 0
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Any(char.IsControl))
        {
            throw new AttachmentValidationException("Attachment filename contains forbidden path, header, or control characters.");
        }

        return trimmed;
    }

    public static string NormalizeMediaType(string? rawMediaType)
    {
        if (string.IsNullOrWhiteSpace(rawMediaType)) { return string.Empty; }
        var core = ContentType.TryParse(rawMediaType, out var parsed)
            ? $"{parsed.MediaType}/{parsed.MediaSubtype}".ToLowerInvariant()
            : rawMediaType.Split(';', 2)[0].Trim().ToLowerInvariant();
        return core switch
        {
            "image/jpg" => "image/jpeg",
            "audio/x-wav" or "audio/wave" => "audio/wav",
            "audio/mp3" => "audio/mpeg",
            "audio/x-m4a" => "audio/mp4",
            "application/x-sqlite3" => SqliteMediaType,
            _ => core,
        };
    }

    public static ValidatedAttachment ValidateUpload(
        string? rawFileName,
        string? rawDeclaredMediaType,
        ReadOnlySpan<byte> bytes,
        bool requireVoiceNote = false,
        int? durationMs = null)
        => ValidateContent(rawFileName, rawDeclaredMediaType, bytes, bytes.Length, AttachmentMagicBytes.ComputeSha256Hex(bytes), requireVoiceNote, durationMs);

    public static ValidatedAttachment ValidateContent(
        string? rawFileName,
        string? rawDeclaredMediaType,
        ReadOnlySpan<byte> head,
        long totalBytes,
        string sha256,
        bool requireVoiceNote = false,
        int? durationMs = null)
    {
        if (totalBytes == 0 || head.Length == 0)
        {
            throw new AttachmentValidationException("Attachment payload must not be empty.", statusCode: 400);
        }

        var fileName = SanitizeFileName(rawFileName);
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext) || BlockedExtensions.Contains(ext))
        {
            throw new AttachmentValidationException($"Attachment file extension '{ext}' is not allowed.", statusCode: 415);
        }

        var mediaType = ResolveMediaType(rawDeclaredMediaType, ext, head);
        if (!TryGetAllowedType(mediaType, out var kind, out var extensions))
        {
            throw new AttachmentValidationException($"Unsupported attachment media type '{mediaType}'.", statusCode: 415);
        }

        EnsureContentMatches(mediaType, kind, ext, extensions, totalBytes, head, requireVoiceNote, durationMs);
        return new ValidatedAttachment(kind, fileName, mediaType, totalBytes, sha256, durationMs);
    }

    private static string ResolveMediaType(string? rawDeclaredMediaType, string ext, ReadOnlySpan<byte> head)
    {
        var mediaType = NormalizeMediaType(rawDeclaredMediaType);
        if (mediaType is "application/octet-stream" or ""
            && ext is ".sqlite" or ".sqlite3" or ".db"
            && AttachmentMagicBytes.Matches(SqliteMediaType, head))
        {
            mediaType = SqliteMediaType;
        }

        if (string.IsNullOrEmpty(mediaType) || BlockedMediaTypes.Contains(mediaType))
        {
            throw new AttachmentValidationException($"Attachment media type '{rawDeclaredMediaType ?? "unknown"}' is not allowed.", statusCode: 415);
        }
        return mediaType;
    }

    private static void EnsureContentMatches(
        string mediaType,
        string kind,
        string ext,
        string[] extensions,
        long totalBytes,
        ReadOnlySpan<byte> head,
        bool requireVoiceNote,
        int? durationMs)
    {
        var kindMaxBytes = MaxBytesForKind(kind, mediaType);
        if (totalBytes > kindMaxBytes)
        {
            throw new AttachmentValidationException($"Attachment exceeds the {kindMaxBytes / (1024 * 1024)} MiB size limit for {kind}.", statusCode: 413);
        }
        if (!extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            throw new AttachmentValidationException($"File extension '{ext}' does not match declared media type '{mediaType}'.", statusCode: 415);
        }
        if (AttachmentMagicBytes.HasDangerousMagicBytes(head))
        {
            throw new AttachmentValidationException("Attachment payload contains disallowed executable or active script signatures.", statusCode: 415);
        }
        if (!AttachmentMagicBytes.Matches(mediaType, head))
        {
            throw new AttachmentValidationException($"Attachment content does not match declared media type '{mediaType}'.", statusCode: 415);
        }
        if (requireVoiceNote && !string.Equals(kind, KindVoiceNote, StringComparison.Ordinal))
        {
            throw new AttachmentValidationException("Voice-note upload requires a supported audio media type.", statusCode: 415);
        }
        if (durationMs is < 0 or > MaxVoiceNoteDurationMs)
        {
            throw new AttachmentValidationException($"Voice-note duration must be between 0 and {MaxVoiceNoteDurationMs} ms.", statusCode: 400);
        }
    }
}
