using System.Globalization;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using SortKey = DigitalBrain.Capabilities.Storage.SortKey;

namespace DigitalBrain.Testing.Conformance.Storage;

public partial class InMemoryStorage : IStorage
{
    public const ItemFlags AllFlags = ItemFlags.Read | ItemFlags.Write | ItemFlags.Trash | ItemFlags.Delete | ItemFlags.Move
        | ItemFlags.Copy | ItemFlags.Rename | ItemFlags.Search | ItemFlags.CreateFolder;

    private readonly Lock _gate = new();
    private readonly Dictionary<ItemId, Node> _nodes = [];
    private readonly Node _root;
    private readonly Node _trash;
    private readonly TimeProvider _time;
    private readonly string _kind;

    public InMemoryStorage(string label = "Memory", Quota? quota = null, ItemFlags flags = AllFlags, InMemoryOperations? operations = null, TimeProvider? time = null, string kind = "memory")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Label = label;
        Quota = quota ?? Quota.Unknown;
        Flags = flags;
        Operations = operations ?? new InMemoryOperations();
        _time = time ?? TimeProvider.System;
        _kind = kind;
        _root = NewNode(label, ItemKind.Folder, null, null);
        _trash = NewNode("Trash", ItemKind.Folder, null, null);
    }

    public string Label { get; }

    public Quota Quota { get; set; }

    public ItemFlags Flags { get; }

    public InMemoryOperations Operations { get; }

    public ItemId Root => _root.Id;

    public ItemId Trash => _trash.Id;

    public void Seed(StorageSeed seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        lock (_gate)
        {
            foreach (var entry in seed.Entries)
            {
                var parts = entry.Path.Split('/');
                var parent = _root;
                foreach (var part in parts[..^1]) { parent = parent.Children.Single(child => child.Name == part); }
                _ = NewNode(parts[^1], entry.Kind, parent, entry.Kind == ItemKind.File ? entry.Bytes.ToArray() : null);
            }
        }
    }

    public ItemId AddFolder(ItemId parent, string name)
    {
        lock (_gate) { return NewNode(name, ItemKind.Folder, Folder(parent), null).Id; }
    }

    public ItemId AddFile(ItemId parent, string name, ReadOnlySpan<byte> bytes)
    {
        var copy = bytes.ToArray();
        lock (_gate) { return NewNode(name, ItemKind.File, Folder(parent), copy).Id; }
    }

    protected virtual void OnCall(string member)
    {
    }

    public Task<StorageDescriptor> Describe(CancellationToken ct = default)
    {
        OnCall(nameof(Describe));
        return Task.FromResult(new StorageDescriptor(Label, _kind, Quota, Flags));
    }

    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
    {
        OnCall(nameof(Roots));
        lock (_gate) { return Task.FromResult<IReadOnlyList<Item>>([ToItem(_root)]); }
    }

    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        OnCall(nameof(List));
        ArgumentNullException.ThrowIfNull(query);
        lock (_gate)
        {
            var items = Sort(Folder(folder).Children.Select(ToItem), query.Sort, query.Descending);
            return Task.FromResult(Paged(items, query.Cursor, query.PageSize));
        }
    }

    public Task<Item> Stat(ItemId id, CancellationToken ct = default)
    {
        OnCall(nameof(Stat));
        lock (_gate) { return Task.FromResult(ToItem(Find(id))); }
    }

    public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        OnCall(nameof(Read));
        RequireFlag(ItemFlags.Read, id);
        lock (_gate)
        {
            var file = File(id);
            return Task.FromResult(new Content(Slice(file.Bytes!, range), MediaType(file.Name), file.Bytes!.Length));
        }
    }

    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        OnCall(nameof(Write));
        ArgumentNullException.ThrowIfNull(plan);
        RequireFlag(Required(plan), plan.Source);
        var operation = await Operations.Start(plan, ct).ConfigureAwait(false);
        OperationResult result;
        try
        {
            lock (_gate) { result = plan.DryRun ? new OperationResult.Planned(Plan(plan)) : Apply(plan); }
        }
        catch (StorageException error) { result = new OperationResult.Failed(error.Code, error.Message); }
        await operation.Report(1).ConfigureAwait(false);
        await operation.Complete(result).ConfigureAwait(false);
        return operation.Id;
    }

    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
    {
        OnCall(nameof(Search));
        ArgumentNullException.ThrowIfNull(query);
        RequireFlag(ItemFlags.Search, query.Within);
        lock (_gate)
        {
            var start = query.Within is { } within ? Folder(within) : _root;
            var found = Descendants(start).Where(node => node.Name.Contains(query.Text, StringComparison.OrdinalIgnoreCase)).Select(ToItem);
            return Task.FromResult(Paged(Sort(found, SortKey.FolderThenName, false), query.Cursor, query.PageSize));
        }
    }

    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
    {
        OnCall(nameof(Ancestors));
        lock (_gate)
        {
            var chain = new List<Item>();
            for (var node = Find(id).Parent; node is not null; node = node.Parent) { chain.Insert(0, ToItem(node)); }
            return Task.FromResult<IReadOnlyList<Item>>(chain);
        }
    }

    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
    {
        OnCall(nameof(OpenRead));
        RequireFlag(ItemFlags.Read, item);
        lock (_gate)
        {
            var file = File(item);
            var bytes = Slice(file.Bytes!, range).ToArray();
            return Task.FromResult(new StorageReadStream(new MemoryStream(bytes, writable: false), bytes.Length, MediaType(file.Name),
                $"\"{file.Version.ToString(CultureInfo.InvariantCulture)}\"", canSeek: true, file.Modified));
        }
    }

    public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        OnCall(nameof(OpenWrite));
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Kind != WriteKind.WriteFile || plan.TargetFolder is not { } folder || plan.Name is null)
        {
            throw new ArgumentException("OpenWrite takes a WriteFile plan.", nameof(plan));
        }
        RequireFlag(ItemFlags.Write, folder);
        lock (_gate)
        {
            var target = Folder(folder);
            if (plan.Conflict == ConflictPolicy.Fail && Child(target, plan.Name) is { } existing) { throw new Conflict(existing.Id); }
        }
        return Task.FromResult<StorageWriteStream>(new WriteHandle(this, plan));
    }
}
