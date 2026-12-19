using System.Reflection;
using System.Text.Json;
using DigitalBrain.Operations;

namespace DigitalBrain.Capabilities.Storage.Tests.Unit;

public sealed class ErrorFacts
{
    public static TheoryData<StorageException, string> Errors() => new()
    {
        { new NotFound(new ItemId("i")), "not-found" },
        { new Conflict(new ItemId("i")), "conflict" },
        { new Denied(new ItemId("i")), "denied" },
        { new QuotaExceeded(null), "quota-exceeded" },
        { new Unavailable(null), "unavailable" },
        { new NeedsAuth(null), "needs-auth" },
        { new Unsupported(null), "unsupported" },
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public void Each_error_has_a_stable_code(StorageException error, string code)
    {
        Assert.Equal(code, error.Code);
        Assert.Contains(code, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Item_flows_through()
    {
        Assert.Equal(new ItemId("i"), new NotFound(new ItemId("i")).Item);
        Assert.Null(new Unavailable(null).Item);
        Assert.True(typeof(StorageException).IsAbstract);
    }
}

public sealed class ContractShapeFacts
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Storage_is_storage_v1()
    {
        var attribute = typeof(IStorage).GetCustomAttribute<CapabilityAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(Capability.Storage.V1, attribute.Id);
    }

    [Theory]
    [InlineData(typeof(OperationStarted), "storage.operation.started")]
    [InlineData(typeof(OperationProgress), "storage.operation.progress")]
    [InlineData(typeof(OperationDone), "storage.operation.done")]
    public void Operation_signals_carry_aliases(Type type, string alias)
    {
        Assert.Equal(alias, type.GetCustomAttribute<SignalAttribute>()!.Alias);
        Assert.True(typeof(Signal).IsAssignableFrom(type));
    }

    [Fact]
    public void Stream_members_have_the_phase_7_shapes()
    {
        var openRead = typeof(IStorage).GetMethod("OpenRead")!;
        Assert.Equal(typeof(Task<StorageReadStream>), openRead.ReturnType);
        Assert.Equal([typeof(ItemId), typeof(ByteRange?), typeof(CancellationToken)], openRead.GetParameters().Select(p => p.ParameterType));
        var openWrite = typeof(IStorage).GetMethod("OpenWrite")!;
        Assert.Equal(typeof(Task<StorageWriteStream>), openWrite.ReturnType);
        Assert.Equal([typeof(WritePlan), typeof(CancellationToken)], openWrite.GetParameters().Select(p => p.ParameterType));
    }

    [Fact]
    public void Every_member_is_described()
        => Assert.All(typeof(IStorage).GetMethods(), method => Assert.NotNull(method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()));

    [Fact]
    public void Stream_handles_are_async_disposable()
    {
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(StorageReadStream)));
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(StorageWriteStream)));
        Assert.Equal(typeof(Stream), typeof(StorageWriteStream).GetProperty("Content")!.PropertyType);
        Assert.Equal(typeof(Task<ItemId>), typeof(StorageWriteStream).GetMethod("Commit")!.ReturnType);
        Assert.Equal(typeof(Task), typeof(StorageWriteStream).GetMethod("Abort")!.ReturnType);
    }

    [Fact]
    public async Task Disposing_an_uncommitted_write_aborts()
    {
        var write = new RecordingWrite();
        await write.DisposeAsync();
        Assert.Equal(1, write.Aborts);

        var committed = new RecordingWrite();
        Assert.Equal(new ItemId("new"), await committed.Commit(TestContext.Current.CancellationToken));
        await committed.DisposeAsync();
        Assert.Equal(0, committed.Aborts);
    }

    [Fact]
    public async Task Read_text_decodes_utf8()
        => Assert.Equal("héllo", await new BytesStorage("héllo"u8.ToArray()).ReadText(new ItemId("a"), TestContext.Current.CancellationToken));

    [Fact]
    public void AByteRangeRoundTripsThroughJson()
    {
        var json = JsonSerializer.Serialize<ByteRange?>(new ByteRange(2, 10), Web);
        var back = JsonSerializer.Deserialize<ByteRange?>(json, Web);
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
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
            => Task.FromResult(new Content(bytes, "text/plain", bytes.Length));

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
