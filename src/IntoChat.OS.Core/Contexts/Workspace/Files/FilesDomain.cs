using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.Apps;

internal readonly record struct StorageConnectionKey
{
    public string Value { get; }

    private StorageConnectionKey(string value) => Value = value;

    public static StorageConnectionKey Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new ArgumentException("A storage connection key is required.", nameof(raw));
        }

        return new StorageConnectionKey(raw.Trim());
    }

    public override string ToString() => Value;
}

internal readonly record struct StorageItemRef(StorageConnectionKey Connection, ItemId ItemId)
{
    public static StorageItemRef Parse(string? connection, string? itemId)
    {
        var conn = StorageConnectionKey.Parse(connection);
        if (string.IsNullOrWhiteSpace(itemId))
        {
            throw new ArgumentException("A storage item id is required.", nameof(itemId));
        }

        return new StorageItemRef(conn, new ItemId(itemId.Trim()));
    }
}

internal readonly record struct ValidFileName
{
    public string Value { get; }

    private ValidFileName(string value) => Value = value;

    public static ValidFileName Parse(string? raw)
    {
        if (!TryParse(raw, out var parsed, out var error))
        {
            throw new ArgumentException(error, nameof(raw));
        }

        return parsed;
    }

    public static bool TryParse(string? raw, out ValidFileName valid, out string error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            valid = default;
            error = "A valid single-segment file or folder name is required.";
            return false;
        }

        var trimmed = raw.Trim();
        if (!SafeRelativePath.TryParse(trimmed, out var safe)
            || safe.Value.Contains('/', StringComparison.Ordinal))
        {
            valid = default;
            error = "A valid single-segment file or folder name is required.";
            return false;
        }

        valid = new ValidFileName(safe.Value);
        error = string.Empty;
        return true;
    }

    public override string ToString() => Value;
}

internal readonly record struct InlineTextContent
{
    public const int MaxBytes = 256 * 1024;

    public string Text { get; }
    public byte[] Utf8Bytes { get; }

    private InlineTextContent(string text, byte[] utf8Bytes)
    {
        Text = text;
        Utf8Bytes = utf8Bytes;
    }

    public static InlineTextContent Parse(string? content)
    {
        var text = content ?? string.Empty;
        var byteCount = Encoding.UTF8.GetByteCount(text);
        if (byteCount > MaxBytes)
        {
            throw new InvalidOperationException("Text files entered here are limited to 256 KiB.");
        }

        return new InlineTextContent(text, Encoding.UTF8.GetBytes(text));
    }
}

internal sealed record FileEntry(
    StorageItemRef Ref,
    string Name,
    ItemKind Kind,
    long? SizeBytes,
    DateTimeOffset? ModifiedAt,
    ItemFlags Flags,
    string? ContentUrl,
    string NeuronUri,
    string? DisplayPath = null)
{
    public DirectoryEntryDto ToDto() => new(
        Connection: Ref.Connection.Value,
        ItemId: Ref.ItemId.Value,
        Name: Name,
        Kind: Kind switch
        {
            ItemKind.Folder => "folder",
            ItemKind.Link => "link",
            _ => "file",
        },
        SizeBytes: Kind == ItemKind.Folder ? null : SizeBytes,
        ModifiedAt: ModifiedAt,
        Flags: FilesContentClassification.FormatFlags(Flags),
        ContentUrl: ContentUrl,
        NeuronUri: NeuronUri,
        DisplayPath: DisplayPath);
}

internal sealed record FolderListing(
    StorageConnectionKey Connection,
    ItemId? FolderId,
    BreadcrumbDto[] Breadcrumbs,
    FileEntry[] Items,
    string? NextCursor,
    string? UploadTicketBaseUrl,
    string? Error)
{
    public DirectoryPageDto ToDto() => new(
        Connection: Connection.Value,
        FolderId: FolderId?.Value,
        Breadcrumbs: Breadcrumbs,
        Items: [.. Items.Select(static e => e.ToDto())],
        NextCursor: NextCursor,
        UploadTicketBaseUrl: UploadTicketBaseUrl,
        Error: Error);
}

internal static class FilesContentClassification
{
    public const int MaxPreviewBytes = 256 * 1024;
    public const int MaxEditableTextChars = 32_000;
    public const long MaxImagePreviewBytes = 10L * 1024 * 1024;

    public static string[] FormatFlags(ItemFlags flags)
    {
        var list = new List<string>(7);
        if (flags.HasFlag(ItemFlags.Read)) { list.Add("read"); }
        if (flags.HasFlag(ItemFlags.Write)) { list.Add("write"); }
        if (flags.HasFlag(ItemFlags.CreateFolder)) { list.Add("create-folder"); }
        if (flags.HasFlag(ItemFlags.Rename)) { list.Add("rename"); }
        if (flags.HasFlag(ItemFlags.Move)) { list.Add("move"); }
        if (flags.HasFlag(ItemFlags.Copy)) { list.Add("copy"); }
        if (flags.HasFlag(ItemFlags.Trash)) { list.Add("trash"); }
        return [.. list];
    }

    public static string FormatStorageLabel(string? rawLabel, string? kind)
    {
        if (string.IsNullOrWhiteSpace(rawLabel))
        {
            return FormatStorageKindLabel(kind);
        }

        var trimmed = rawLabel.Trim();
        return IsOpaqueHexOrGuid(trimmed) ? FormatStorageKindLabel(kind) : trimmed;
    }

    public static string FormatStorageKindLabel(string? kind) => (kind ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "windows" => "Windows Storage",
        "local" or "local-disk" => "Local Disk",
        "google-drive" => "Google Drive",
        "onedrive" => "OneDrive",
        "dropbox" => "Dropbox",
        "s3" => "Cloud Storage",
        _ => "Connected Storage",
    };

    public static string NeuronUriOf(BrainId brain, string connection, Item item, IReadOnlyList<Item>? ancestors = null)
    {
        var segments = (ancestors ?? [])
            .Skip(1)
            .Select(static folder => SlugSegment(folder.Name))
            .Append(SlugSegment(item.Name))
            .Where(static segment => segment.Length > 0);
        return $"neuron://{brain.Value}/{SlugSegment(connection)}.files/{string.Join("/", segments)}";
    }

    public static string SlugSegment(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_') { builder.Append(ch); }
            else if (char.IsWhiteSpace(ch) || ch is '/' or '\\') { builder.Append('-'); }
        }

        return builder.ToString().Trim('-');
    }

    public static bool IsImage(string name) => HasExtension(name, ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".bmp", ".ico", ".avif", ".tiff", ".tif");
    public static bool IsAudio(string name) => HasExtension(name, ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma");
    public static bool IsVideo(string name) => HasExtension(name, ".mp4", ".webm", ".mov", ".mkv", ".avi", ".m4v");
    public static bool IsPdf(string name) => HasExtension(name, ".pdf");
    public static bool IsMarkdown(string name) => HasExtension(name, ".md", ".markdown");
    public static bool IsCode(string name) => HasExtension(name, ".cs", ".dart", ".ts", ".js", ".py", ".json", ".yaml", ".yml", ".xml", ".html", ".htm", ".css", ".scss", ".sql", ".sh", ".ps1", ".bat", ".rs", ".go", ".java", ".cpp", ".c", ".h");
    public static bool IsText(string name) => IsMarkdown(name) || IsCode(name) || HasExtension(name, ".txt", ".csv", ".tsv", ".log", ".env", ".ini", ".conf");

    private static bool HasExtension(string name, params string[] extensions)
    {
        var ext = Path.GetExtension(name);
        return extensions.Any(candidate => ext.Equals(candidate, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsOpaqueHexOrGuid(string value)
    {
        if (value.Length == 32 && value.All(Uri.IsHexDigit)) { return true; }
        if (value.Length == 36 && Guid.TryParse(value, out _)) { return true; }
        return false;
    }
}
