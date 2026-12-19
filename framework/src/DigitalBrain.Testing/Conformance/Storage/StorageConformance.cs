using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Storage;

public sealed record StorageSubject(IStorage Storage, IOperationsProbe Operations, IReadOnlyList<ItemId>? HostileIds = null);

public abstract partial class StorageConformance<TStorage> : ConformanceHarness<StorageSubject> where TStorage : IStorage
{
    private const int MaxAncestors = 32;

    protected abstract Task<StorageSubject> Connect(StorageSeed seed, CancellationToken ct);

    protected sealed override Task<StorageSubject> ConnectSubject(CancellationToken ct) => Connect(StorageSeed.Canonical, ct);

    protected sealed override void ValidateSubject(StorageSubject subject)
    {
        Assert.NotNull(subject.Storage);
        Assert.NotNull(subject.Operations);
    }

    protected virtual ItemId MissingId() => new($"kit-missing-{Guid.NewGuid():N}");

    protected virtual async Task<ItemId> SeedFolder(IStorage storage, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        Assert.NotEmpty(roots);
        return roots[0].Id;
    }

    [Fact(Timeout = Timeout)]
    public async Task DescribeReportsTriStateQuota()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var descriptor = await s.Storage.Describe(ct).ConfigureAwait(false);
        Assert.False(string.IsNullOrWhiteSpace(descriptor.Label), "the descriptor has no label");
        Assert.False(string.IsNullOrWhiteSpace(descriptor.Kind), "the descriptor has no kind");
        var quota = descriptor.Quota;
        Assert.NotNull(quota);
        switch (quota.State)
        {
            case QuotaState.Known:
                Assert.NotNull(quota.Used);
                Assert.NotNull(quota.Total);
                Assert.True(quota.Total >= quota.Used, "known quota total is below used");
                break;
            case QuotaState.Unknown:
                Assert.Null(quota.Used);
                Assert.Null(quota.Total);
                break;
            case QuotaState.Unlimited:
                Assert.Null(quota.Total);
                break;
            default:
                Assert.Fail($"undefined quota state {quota.State}");
                break;
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task RootsAreNonEmptyAndStatable()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var roots = await s.Storage.Roots(ct).ConfigureAwait(false);
        Assert.NotEmpty(roots);
        foreach (var root in roots)
        {
            var stat = await s.Storage.Stat(root.Id, ct).ConfigureAwait(false);
            Assert.Equal(ItemKind.Folder, stat.Kind);
            Assert.Equal(root.Id, stat.Id);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ListPagesCoverEveryItemExactlyOnce()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var many = await Child(s.Storage, await SeedFolder(s.Storage, ct).ConfigureAwait(false), StorageSeed.ManyFolder, ct).ConfigureAwait(false);
        var ids = new List<ItemId>();
        var names = new List<string>();
        var pages = 0;
        string? cursor = null;
        do
        {
            var page = await s.Storage.List(many.Id, new ListQuery(cursor, 100), ct).ConfigureAwait(false);
            Assert.True(page.Items.Count <= 100, $"page {pages} holds {page.Items.Count} items, above the page size");
            ids.AddRange(page.Items.Select(item => item.Id));
            names.AddRange(page.Items.Select(item => item.Name));
            cursor = page.NextCursor;
            pages++;
            Assert.True(pages <= 10, "the cursor never ends");
        }
        while (cursor is not null);

        Assert.Equal(StorageSeed.ManyCount, ids.Count);
        Assert.Equal(StorageSeed.ManyCount, ids.Distinct().Count());
        Assert.Equal(3, pages);
        Assert.Equal(Enumerable.Range(0, StorageSeed.ManyCount).Select(StorageSeed.ManyName).Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
    }

    [Fact(Timeout = Timeout)]
    public async Task ListIsSortedFolderThenName()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var ascending = await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false);
        var expected = ascending.OrderBy(item => item.Kind == ItemKind.Folder ? 0 : 1).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Select(item => item.Name).ToList();
        Assert.Equal(expected, ascending.Select(item => item.Name));
        Assert.Contains(StorageSeed.PlanName, expected);
        Assert.Contains(StorageSeed.NotesFolder, expected);

        var descending = await All(s.Storage, folder, new ListQuery(Descending: true), ct).ConfigureAwait(false);
        expected.Reverse();
        Assert.Equal(expected, descending.Select(item => item.Name));
    }

    [Fact(Timeout = Timeout)]
    public async Task ListReportsKindsAndSizes()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var items = await All(s.Storage, await SeedFolder(s.Storage, ct).ConfigureAwait(false), new ListQuery(), ct).ConfigureAwait(false);
        var plan = Assert.Single(items, item => item.Name == StorageSeed.PlanName);
        Assert.Equal(ItemKind.File, plan.Kind);
        Assert.Equal(StorageSeed.PlanBytes.Length, plan.Size);
        foreach (var name in new[] { StorageSeed.NotesFolder, StorageSeed.ManyFolder, StorageSeed.DeepChain[0] })
        {
            Assert.Equal(ItemKind.Folder, Assert.Single(items, item => item.Name == name).Kind);
        }
    }

    private static async Task Require(StorageSubject subject, ItemFlags flag, CancellationToken ct)
    {
        var flags = (await subject.Storage.Describe(ct).ConfigureAwait(false)).Flags;
        Assert.SkipUnless(flags.HasFlag(flag), $"{typeof(TStorage).Name} does not offer {flag}");
    }

    private Task<Item> Plan(StorageSubject subject, CancellationToken ct)
        => PlanCore(subject, ct);

    private async Task<Item> PlanCore(StorageSubject subject, CancellationToken ct)
        => await Child(subject.Storage, await SeedFolder(subject.Storage, ct).ConfigureAwait(false), StorageSeed.PlanName, ct).ConfigureAwait(false);

    private static async Task<Item> Child(IStorage storage, ItemId folder, string name, CancellationToken ct)
    {
        var items = await All(storage, folder, new ListQuery(), ct).ConfigureAwait(false);
        var match = items.Where(item => item.Name == name).ToList();
        Assert.True(match.Count == 1, $"folder {folder.Value} holds {match.Count} items named {name}");
        return match[0];
    }

    private static async Task<List<Item>> All(IStorage storage, ItemId folder, ListQuery query, CancellationToken ct)
    {
        var items = new List<Item>();
        var cursor = query.Cursor;
        for (var pages = 0; ; pages++)
        {
            Assert.True(pages < 100, $"listing {folder.Value} never ends");
            var page = await storage.List(folder, query with { Cursor = cursor }, ct).ConfigureAwait(false);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
            if (cursor is null) { return items; }
        }
    }

    private static async Task<OperationResult> Run(StorageSubject subject, WritePlan plan, CancellationToken ct)
    {
        OperationId id;
        try
        {
            id = await subject.Storage.Write(plan, ct).ConfigureAwait(false);
        }
        catch (StorageException error)
        {
            return new OperationResult.Failed(error.Code, error.Message);
        }
        return await subject.Operations.WaitFor(id, ct).ConfigureAwait(false);
    }

    private static async Task Succeeds(StorageSubject subject, WritePlan plan, CancellationToken ct)
    {
        var result = await Run(subject, plan, ct).ConfigureAwait(false);
        Assert.True(result is OperationResult.Succeeded, $"{plan.Kind} {plan.Name} ended {result}");
    }

    private static async Task<byte[]> Drain(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
        return buffer.ToArray();
    }
}
