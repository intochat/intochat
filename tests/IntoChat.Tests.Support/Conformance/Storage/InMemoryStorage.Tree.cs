using System.Globalization;
using System.Security.Cryptography;
using IntoChat.Capabilities.Storage;
using IntoChat.Sdk.Storage;
using SortKey = IntoChat.Sdk.Storage.SortKey;

namespace IntoChat.Testing.Conformance.Storage;

public partial class InMemoryStorage
{
    private void RequireFlag(ItemFlags flag, ItemId? item)
    {
        if (!Flags.HasFlag(flag)) { throw new Unsupported(item); }
    }

    private Node Find(ItemId id)
    {
        var value = id.Value ?? string.Empty;
        if (value.Contains('/', StringComparison.Ordinal) || value.Contains('\\', StringComparison.Ordinal) || value.Contains("..", StringComparison.Ordinal))
        {
            throw new Denied(id);
        }
        return _nodes.TryGetValue(id, out var node) ? node : throw new NotFound(id);
    }

    private Node Folder(ItemId id) => Find(id) is { Kind: ItemKind.Folder } folder ? folder : throw new Unsupported(id);

    private Node File(ItemId id) => Find(id) is { Kind: ItemKind.File } file ? file : throw new Unsupported(id);

    private Node Movable(ItemId id)
    {
        var node = Find(id);
        return node == _root || node == _trash ? throw new Denied(id) : node;
    }

    private static Node? Child(Node folder, string name) =>
        folder.Children.FirstOrDefault(child => string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (var child in node.Children)
        {
            yield return child;
            foreach (var below in Descendants(child)) { yield return below; }
        }
    }

    private Node NewNode(string name, ItemKind kind, Node? parent, byte[]? bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var node = new Node(new ItemId($"m:{Guid.NewGuid():N}"), name, kind, kind == ItemKind.File ? bytes ?? [] : null, _time.GetUtcNow());
        _nodes[node.Id] = node;
        if (parent is not null) { Attach(parent, node); }
        return node;
    }

    private static void Attach(Node folder, Node node)
    {
        node.Parent = folder;
        folder.Children.Add(node);
    }

    private static void Detach(Node node)
    {
        node.Parent?.Children.Remove(node);
        node.Parent = null;
    }

    private Item ToItem(Node node)
    {
        var actions = Flags & ~(ItemFlags.Shared | ItemFlags.CloudOnly);
        if (node == _root) { actions &= ItemFlags.Read | ItemFlags.Write | ItemFlags.Search | ItemFlags.CreateFolder; }
        if (node.Kind == ItemKind.File) { actions &= ~(ItemFlags.Search | ItemFlags.CreateFolder); }
        return new Item(node.Id, node.Name, node.Kind, node.Bytes?.LongLength, node.Modified, actions,
            node.Bytes is { } bytes ? $"sha256:{Convert.ToHexStringLower(SHA256.HashData(bytes))}" : null);
    }

    private static List<Item> Sort(IEnumerable<Item> items, SortKey sort, bool descending)
    {
        var ordered = sort switch
        {
            SortKey.Name => items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
            SortKey.Modified => items.OrderBy(item => item.Modified),
            SortKey.Size => items.OrderBy(item => item.Size ?? 0),
            _ => items.OrderBy(item => item.Kind == ItemKind.Folder ? 0 : 1).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
        };
        var list = ordered.ThenBy(item => item.Name, StringComparer.Ordinal).ThenBy(item => item.Id.Value, StringComparer.Ordinal).ToList();
        if (descending) { list.Reverse(); }
        return list;
    }

    private static Page<Item> Paged(List<Item> items, string? cursor, int pageSize)
    {
        var offset = 0;
        if (cursor is not null && (!cursor.StartsWith("o:", StringComparison.Ordinal)
            || !int.TryParse(cursor.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out offset) || offset > items.Count))
        {
            throw new ArgumentException("Unknown cursor.", nameof(cursor));
        }
        var page = items.Skip(offset).Take(pageSize).ToList();
        var next = offset + page.Count;
        return new Page<Item>(page, next < items.Count ? $"o:{next.ToString(CultureInfo.InvariantCulture)}" : null);
    }

    private static ReadOnlyMemory<byte> Slice(byte[] bytes, ByteRange? range)
    {
        if (range is not { } r) { return bytes; }
        var start = (int)Math.Min(r.Offset, bytes.Length);
        var length = (int)Math.Min(r.Length ?? long.MaxValue, bytes.Length - start);
        return bytes.AsMemory(start, length);
    }

    private static string MediaType(string name) => Path.GetExtension(name).ToUpperInvariant() switch
    {
        ".TXT" => "text/plain",
        ".JSON" => "application/json",
        _ => "application/octet-stream",
    };

    private sealed class Node(ItemId id, string name, ItemKind kind, byte[]? bytes, DateTimeOffset modified)
    {
        public ItemId Id { get; } = id;

        public string Name { get; set; } = name;

        public ItemKind Kind { get; } = kind;

        public byte[]? Bytes { get; set; } = bytes;

        public DateTimeOffset Modified { get; private set; } = modified;

        public long Version { get; private set; }

        public Node? Parent { get; set; }

        public List<Node> Children { get; } = [];

        public void Touch(TimeProvider time)
        {
            Modified = time.GetUtcNow();
            Version++;
        }
    }

    private sealed class WriteHandle(InMemoryStorage owner, WritePlan plan) : StorageWriteStream(new MemoryStream())
    {
        protected override Task<ItemId> CommitCore(CancellationToken ct) =>
            Task.FromResult(owner.CommitWrite(plan, ((MemoryStream)Content).ToArray()));

        protected override Task AbortCore(CancellationToken ct) => Task.CompletedTask;
    }
}
