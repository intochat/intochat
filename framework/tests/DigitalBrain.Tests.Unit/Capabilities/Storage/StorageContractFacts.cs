using System.Reflection;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;

namespace DigitalBrain.Capabilities.Storage.Tests.Unit;

public sealed class StorageContractFacts
{
    private static readonly ItemId Folder = new("f");
    private static readonly ItemId File = new("x");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Quota_EnforcesInvariantsAndRoundTripsJson()
    {
        var known = Quota.Known(10, 100);
        Assert.Equal((QuotaState.Known, (long?)10, (long?)100, false), (known.State, known.Used, known.Total, known.Pooled));

        var unlimited = Quota.Unlimited(10);
        Assert.Equal((QuotaState.Unlimited, (long?)10, (long?)null), (unlimited.State, unlimited.Used, unlimited.Total));
        Assert.Equal((QuotaState.Unknown, (long?)null, (long?)null), (Quota.Unknown.State, Quota.Unknown.Used, Quota.Unknown.Total));

        Assert.Throws<ArgumentOutOfRangeException>(() => Quota.Known(101, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => Quota.Known(-1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => Quota.Known(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Quota(QuotaState.Unknown, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Quota(QuotaState.Known, null, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Quota(QuotaState.Unlimited, 1, 10));

        foreach (var quota in new[] { Quota.Known(1, 2, pooled: true), Quota.Unlimited(5), Quota.Unknown })
        {
            Assert.Equal(quota, JsonSerializer.Deserialize<Quota>(JsonSerializer.Serialize(quota)));
        }
        Assert.NotEqual(Quota.Unlimited(0).State, Quota.Unknown.State);
    }

    [Fact]
    public void ItemIdAndQueries_EnforceOpacityDefaultsAndClamping()
    {
        Assert.Equal(new ItemId("a/B"), new ItemId("a/B"));
        Assert.NotEqual(new ItemId("a/B"), new ItemId("a/b"));

        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        Assert.Equal(["Value"], typeof(ItemId).GetProperties(all).Select(p => p.Name));
        var extraMethods = typeof(ItemId).GetMethods(all).Where(m => !m.IsSpecialName).Select(m => m.Name)
            .Where(n => n is not ("ToString" or "Equals" or "GetHashCode" or "Deconstruct")).ToList();
        Assert.Empty(extraMethods);

        var query = new ListQuery();
        Assert.Equal((100, SortKey.FolderThenName, false, (string?)null), (query.PageSize, query.Sort, query.Descending, query.Cursor));

        foreach (var (asked, expected) in new[] { (0, 1), (-5, 1), (5000, 1000), (250, 250) })
        {
            Assert.Equal(expected, new ListQuery(PageSize: asked).PageSize);
            Assert.Equal(expected, new SearchQuery("x", PageSize: asked).PageSize);
            Assert.Equal(expected, (new ListQuery() with { PageSize = asked }).PageSize);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new ListQuery(Sort: (SortKey)99));
        Assert.Equal(SearchMode.Name, new SearchQuery("x").Mode);
        Assert.Throws<ArgumentException>(() => new SearchQuery(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SearchQuery("x", (SearchMode)7));
    }

    [Fact]
    public void WritePlansAndErrors_MaintainDefaultsAndStableCodes()
    {
        WritePlan[] plans =
        [
            WritePlan.CreateFolder(Folder, "n"),
            WritePlan.WriteFile(Folder, "n", new byte[] { 1 }),
            WritePlan.Move(File, Folder),
            WritePlan.Copy(File, Folder),
            WritePlan.Rename(File, "m"),
            WritePlan.Delete(File),
        ];
        foreach (var plan in plans)
        {
            Assert.Equal(ConflictPolicy.Fail, plan.Conflict);
            Assert.False(plan.DryRun);
        }

        Assert.False(WritePlan.Delete(File).Permanent);
        Assert.True(WritePlan.Delete(File, permanent: true).Permanent);
        Assert.Equal(ConflictPolicy.Overwrite, WritePlan.Copy(File, Folder, ConflictPolicy.Overwrite).Conflict);
        OperationPlan dry = WritePlan.Move(File, Folder) with { DryRun = true };
        Assert.True(dry.DryRun);

        (StorageException Error, string Code)[] errors =
        [
            (new NotFound(new ItemId("i")), "not-found"),
            (new Conflict(new ItemId("i")), "conflict"),
            (new Denied(new ItemId("i")), "denied"),
            (new QuotaExceeded(null), "quota-exceeded"),
            (new Unavailable(null), "unavailable"),
            (new NeedsAuth(null), "needs-auth"),
            (new Unsupported(null), "unsupported"),
        ];
        foreach (var (error, code) in errors)
        {
            Assert.Equal(code, error.Code);
            Assert.Contains(code, error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(new ItemId("i"), new NotFound(new ItemId("i")).Item);
        Assert.Null(new Unavailable(null).Item);
        Assert.True(typeof(StorageException).IsAbstract);
    }

    [Fact]
    public async Task ContractShapeAndStreamLifecycle_ConformToStorageV1()
    {
        Assert.Equal(Capability.Storage.V1, typeof(IStorage).GetCustomAttribute<CapabilityAttribute>()?.Id);
        foreach (var (type, alias) in new[]
        {
            (typeof(OperationStarted), "storage.operation.started"),
            (typeof(OperationProgress), "storage.operation.progress"),
            (typeof(OperationDone), "storage.operation.done"),
        })
        {
            Assert.Equal(alias, type.GetCustomAttribute<SignalAttribute>()!.Alias);
            Assert.True(typeof(Signal).IsAssignableFrom(type));
        }

        Assert.All(typeof(IStorage).GetMethods(), m => Assert.NotNull(m.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()));
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(StorageReadStream)));
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(StorageWriteStream)));

        var write = new RecordingWrite();
        await write.DisposeAsync();
        Assert.Equal(1, write.Aborts);

        var committed = new RecordingWrite();
        Assert.Equal(new ItemId("new"), await committed.Commit(TestContext.Current.CancellationToken));
        await committed.DisposeAsync();
        Assert.Equal(0, committed.Aborts);

        Assert.Equal("héllo", await new BytesStorage("héllo"u8.ToArray()).ReadText(new ItemId("a"), TestContext.Current.CancellationToken));

        var back = JsonSerializer.Deserialize<ByteRange?>(JsonSerializer.Serialize<ByteRange?>(new ByteRange(2, 10), Web), Web);
        Assert.Equal((2L, (long?)10), (back!.Value.Offset, back.Value.Length));
    }

    private sealed class RecordingWrite() : StorageWriteStream(new MemoryStream())
    {
        public int Aborts { get; private set; }
        protected override Task<ItemId> CommitCore(CancellationToken ct) => Task.FromResult(new ItemId("new"));
        protected override Task AbortCore(CancellationToken ct) { Aborts++; return Task.CompletedTask; }
    }

    private sealed class BytesStorage(byte[] bytes) : IStorage
    {
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => Task.FromResult(new Content(bytes, "text/plain", bytes.Length));
        public Task<StorageDescriptor> Describe(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
