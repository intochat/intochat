using DigitalBrain.Capabilities.Storage;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Storage;

public abstract partial class StorageConformance<TStorage>
{
    [Fact(Timeout = Timeout)]
    public async Task StatReportsNameKindAndSize()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        var stat = await s.Storage.Stat(plan.Id, ct).ConfigureAwait(false);
        Assert.Equal(StorageSeed.PlanName, stat.Name);
        Assert.Equal(ItemKind.File, stat.Kind);
        Assert.Equal(StorageSeed.PlanBytes.Length, stat.Size);
    }

    [Fact(Timeout = Timeout)]
    public async Task ItemIdsRoundTrip()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var items = await All(s.Storage, await SeedFolder(s.Storage, ct).ConfigureAwait(false), new ListQuery(), ct).ConfigureAwait(false);
        Assert.NotEmpty(items);
        foreach (var item in items)
        {
            Assert.False(string.IsNullOrEmpty(item.Id.Value), $"{item.Name} has an empty id");
            var stat = await s.Storage.Stat(item.Id, ct).ConfigureAwait(false);
            Assert.Equal(item.Name, stat.Name);
            Assert.Equal(item.Kind, stat.Kind);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ItemFlagsStayWithinTheDescriptor()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var descriptor = await s.Storage.Describe(ct).ConfigureAwait(false);
        var offered = descriptor.Flags | ItemFlags.Shared | ItemFlags.CloudOnly;
        var items = await All(s.Storage, await SeedFolder(s.Storage, ct).ConfigureAwait(false), new ListQuery(), ct).ConfigureAwait(false);
        foreach (var item in items)
        {
            Assert.True((item.Flags & ~offered) == ItemFlags.None, $"{item.Name} has flags {item.Flags} beyond the storage's {descriptor.Flags}");
        }
        if (descriptor.Flags.HasFlag(ItemFlags.Read))
        {
            Assert.True(Assert.Single(items, item => item.Name == StorageSeed.PlanName).Flags.HasFlag(ItemFlags.Read), "Plan.txt is not readable");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task UnknownIdIsNotFound()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var missing = MissingId();
        var error = await Assert.ThrowsAnyAsync<StorageException>(() => s.Storage.Stat(missing, ct)).ConfigureAwait(false);
        Assert.Equal("not-found", error.Code);
    }

    [Fact(Timeout = Timeout)]
    public async Task OutsideConfinementIsDenied()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var hostile = s.HostileIds ?? [];
        Assert.SkipWhen(hostile.Count == 0, $"{typeof(TStorage).Name} supplies no hostile ids");
        foreach (var id in hostile)
        {
            foreach (var call in new Func<Task>[] { () => s.Storage.Stat(id, ct), () => s.Storage.List(id, new ListQuery(), ct), () => s.Storage.Read(id, null, ct) })
            {
                var error = await Assert.ThrowsAnyAsync<StorageException>(call).ConfigureAwait(false);
                Assert.True(error.Code == "denied", $"hostile id {id.Value} gave {error.Code}, not denied");
            }
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ReadReturnsBytesAndRange()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        var whole = await s.Storage.Read(plan.Id, null, ct).ConfigureAwait(false);
        Assert.True(whole.Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "Plan.txt bytes differ from the seed");
        Assert.False(string.IsNullOrWhiteSpace(whole.MediaType), "no media type");

        var range = await s.Storage.Read(plan.Id, new ByteRange(2, 3), ct).ConfigureAwait(false);
        Assert.True(range.Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span.Slice(2, 3)), "range (2, 3) of Plan.txt differs");
        if (range.TotalLength is { } total) { Assert.Equal(StorageSeed.PlanBytes.Length, total); }

        var notes = await Child(s.Storage, await SeedFolder(s.Storage, ct).ConfigureAwait(false), StorageSeed.NotesFolder, ct).ConfigureAwait(false);
        var note = await Child(s.Storage, notes.Id, StorageSeed.NoteName, ct).ConfigureAwait(false);
        Assert.Equal(StorageSeed.NoteText, await s.Storage.ReadText(note.Id, ct).ConfigureAwait(false));
    }

    [Fact(Timeout = Timeout)]
    public async Task AncestorsEndAtARootWithoutCycles()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        Item? parent = null;
        foreach (var name in StorageSeed.DeepChain)
        {
            parent = await Child(s.Storage, parent?.Id ?? folder, name, ct).ConfigureAwait(false);
        }
        var leaf = await Child(s.Storage, parent!.Id, StorageSeed.LeafName, ct).ConfigureAwait(false);

        var chain = await s.Storage.Ancestors(leaf.Id, ct).ConfigureAwait(false);
        var roots = (await s.Storage.Roots(ct).ConfigureAwait(false)).Select(root => root.Id).ToHashSet();
        Assert.NotEmpty(chain);
        Assert.True(chain.Count <= MaxAncestors, $"ancestor chain of {leaf.Id.Value} has {chain.Count} entries");
        Assert.Equal(chain.Count, chain.Select(item => item.Id).Distinct().Count());
        Assert.Contains(chain[0].Id, roots);
        Assert.Equal(parent.Id, chain[^1].Id);
        Assert.DoesNotContain(chain, item => item.Id == leaf.Id);
    }

    [Fact(Timeout = Timeout)]
    public async Task SearchByNameFindsSeededFile()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Search, ct).ConfigureAwait(false);
        var found = new List<Item>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await s.Storage.Search(new SearchQuery("plan", Cursor: cursor), ct).ConfigureAwait(false);
            found.AddRange(page.Items);
            cursor = page.NextCursor;
            Assert.True(++pages <= 20, "the search cursor never ends");
        }
        while (cursor is not null);
        Assert.Contains(found, item => item.Name == StorageSeed.PlanName && item.Kind == ItemKind.File);
    }
}
