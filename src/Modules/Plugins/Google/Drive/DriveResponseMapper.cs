using System.Globalization;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Google.Drive;

internal static class DriveResponseMapper
{
    public const string FolderType = "application/vnd.google-apps.folder";
    public const string ShortcutType = "application/vnd.google-apps.shortcut";

    public static Item ToItem(JsonElement file, ItemFlags offered)
    {
        var type = file.TryGetProperty("mimeType", out var mime) ? mime.GetString() : null;
        var kind = type == FolderType ? ItemKind.Folder : type == ShortcutType ? ItemKind.Link : ItemKind.File;
        long? size = file.TryGetProperty("size", out var sizeElement) && long.TryParse(sizeElement.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        DateTimeOffset? modified = file.TryGetProperty("modifiedTime", out var time)
            && DateTimeOffset.TryParse(time.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : null;
        ItemId? target = kind == ItemKind.Link && file.TryGetProperty("shortcutDetails", out var details) && details.TryGetProperty("targetId", out var targetId)
            ? new ItemId(targetId.GetString()!) : null;
        return new Item(new ItemId(file.GetProperty("id").GetString()!), file.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "", kind,
            kind == ItemKind.File ? size : null, modified, Flags(file, offered), file.TryGetProperty("md5Checksum", out var md5) ? md5.GetString() : null, target);
    }

    public static ItemFlags Flags(JsonElement file, ItemFlags offered)
    {
        var flags = ItemFlags.Read;
        var folder = file.TryGetProperty("mimeType", out var type) && type.GetString() == FolderType;
        if (file.TryGetProperty("capabilities", out var capabilities))
        {
            if (capabilities.TryGetProperty("canTrash", out var trash) && trash.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Trash; }
            if (capabilities.TryGetProperty("canDelete", out var delete) && delete.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Delete; }
            if (!folder && capabilities.TryGetProperty("canModifyContent", out var edit) && edit.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Write; }
            if (capabilities.TryGetProperty("canRename", out var rename) && rename.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Rename; }
            if ((capabilities.TryGetProperty("canMoveItemWithinDrive", out var move) && move.ValueKind == JsonValueKind.True)
                || (capabilities.TryGetProperty("canMoveItemOutOfDrive", out var moveOut) && moveOut.ValueKind == JsonValueKind.True)) { flags |= ItemFlags.Move; }
            if (capabilities.TryGetProperty("canCopy", out var copy) && copy.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Copy; }
            if (folder && capabilities.TryGetProperty("canListChildren", out var list) && list.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Copy; }
            if (capabilities.TryGetProperty("canAddChildren", out var add) && add.ValueKind == JsonValueKind.True) { flags |= ItemFlags.CreateFolder | ItemFlags.Write; }
        }
        return flags & offered;
    }

    public static string OrderBy(DigitalBrain.Capabilities.Storage.SortKey sort, bool descending)
    {
        var keys = sort switch
        {
            DigitalBrain.Capabilities.Storage.SortKey.Name => ["name_natural"],
            DigitalBrain.Capabilities.Storage.SortKey.Modified => ["modifiedTime"],
            DigitalBrain.Capabilities.Storage.SortKey.Size => ["quotaBytesUsed"],
            _ => new[] { "folder", "name_natural" },
        };
        return string.Join(',', keys.Select(key => descending ? key + " desc" : key));
    }

    public static byte[] Slice(byte[] bytes, ByteRange? range)
    {
        if (range is not { } r) { return bytes; }
        var offset = (int)Math.Min(r.Offset, bytes.Length);
        var length = r.Length is { } l ? (int)Math.Min(l, bytes.Length - offset) : bytes.Length - offset;
        return bytes.AsSpan(offset, length).ToArray();
    }

    public static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    internal sealed class ResponseStream(HttpResponseMessage response, Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); response.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
