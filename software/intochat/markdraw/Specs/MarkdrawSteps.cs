using IntoChat.Software.Markdraw.Contracts;
using IntoChat.Software.Markdraw.Internal;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Markdraw.Specs;

[Binding]
public sealed class MarkdrawSteps : IAsyncDisposable
{
    private SoftwareTestHarness<MarkdrawSoftware>? _harness;
    private readonly InMemoryStorageMount _cloudStorage = new("cloud");
    private MarkdrawScreen? _screen;
    private long _revisionsCount;
    private MeterListener? _meterListener;

    [When(@"""(.*)"" upserts nodes ""(.*)"" and ""(.*)"" on board ""(.*)"" and connects ""(.*)"" -> ""(.*)"" labeled ""(.*)""")]
    public async Task WhenUpsertsAndConnects(
        string user,
        string nodeA,
        string nodeB,
        string boardId,
        string fromId,
        string toId,
        string edgeLabel)
    {
        _harness = await SoftwareTestHarness<MarkdrawSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services => services.AddSingleton<IStorageMounts>(new FakeStorageMounts(_cloudStorage)));

        var board = _harness.Get<IMarkdrawCanvas>(boardId);
        await board.UpsertNodeAsync(new MarkdrawNode(nodeA, nodeA.ToUpperInvariant(), 100, 120));
        await board.UpsertNodeAsync(new MarkdrawNode(nodeB, nodeB.ToUpperInvariant(), 360, 120));
        await board.ConnectAsync(fromId, toId, edgeLabel);
    }

    [When(@"exports board ""(.*)"" to ""(.*)""")]
    public async Task WhenExportsBoard(string boardId, string targetUri)
    {
        var board = _harness!.Get<IMarkdrawCanvas>(boardId);
        var exported = await board.ExportSvgAsync(new StorageUri(targetUri));
        Assert.Equal("image/svg+xml", exported.MediaType);
    }

    [When(@"removes node ""(.*)"" and deactivates/reactivates board ""(.*)""")]
    public async Task WhenRemovesNodeAndDeactivates(string nodeId, string boardId)
    {
        var board = _harness!.Get<IMarkdrawCanvas>(boardId);
        await board.RemoveNodeAsync(nodeId);
        await _harness.DeactivateGrainAsync<IMarkdrawCanvas>();
    }

    [Then(@"board ""(.*)"" contains 1 node \(""(.*)""\) and 0 dangling edges")]
    public async Task ThenBoardContainsNodeAndNoEdges(string boardId, string expectedNodeId)
    {
        var snapshot = await _harness!.Get<IMarkdrawCanvas>(boardId).GetSnapshotAsync();
        Assert.Single(snapshot.Nodes);
        Assert.Equal(expectedNodeId, snapshot.Nodes[0].Id);
        Assert.Empty(snapshot.Edges);
    }

    [Then(@"""(.*)"" exists in Storage")]
    public void ThenExistsInStorage(string storageUri)
    {
        var relative = storageUri["storage://cloud/".Length..];
        Assert.True(_cloudStorage.ContainsFile(relative), $"Expected '{relative}' to exist in storage.");
    }

    [Given(@"""(.*)"" is at Revision (\d+)")]
    public async Task GivenMarkdrawIsAtRevision(string screenAlias, int revision)
    {
        Assert.Equal("app.markdraw", screenAlias);
        _revisionsCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.markdraw.revisions")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.markdraw.revisions")
            {
                Interlocked.Add(ref _revisionsCount, measurement);
            }
        });
        _meterListener.Start();

        _harness = await SoftwareTestHarness<MarkdrawSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<IStorageMounts>(new FakeStorageMounts(_cloudStorage)));

        _screen = (MarkdrawScreen)_harness.Get<IMarkdrawScreen>("default");
        await _screen.Open();
        await _screen.On(new MarkdrawSeedRevision(revision));
    }

    [When(@"a stale update with baseRevision (\d+) is submitted")]
    public async Task WhenStaleUpdateIsSubmitted(int baseRevision)
    {
        await _screen!.On(new MarkdrawAddNode("Stale Node", baseRevision));
    }

    [Then(@"it is rejected without corrupting Revision (\d+)")]
    public async Task ThenRejectedWithoutCorruptingRevision(int expectedRevision)
    {
        var json = ViewValidation.Serialize(_screen!.Render());
        Assert.Contains($"Revision #{expectedRevision}", json, StringComparison.Ordinal);
        Assert.Contains("Rejected stale update", json, StringComparison.Ordinal);

        // Now verify valid baseRevision increments monotonically to Revision + 1
        await _screen.On(new MarkdrawAddNode("Fresh Node", expectedRevision));
        var nextJson = ViewValidation.Serialize(_screen.Render());
        Assert.Contains($"Revision #{expectedRevision + 1}", nextJson, StringComparison.Ordinal);

        // Also verify markdraw_compose toolContributor emits valid SVG
        var contributor = new MarkdrawToolContributor();
        using var args = JsonDocument.Parse("{\"boardId\":\"arch-v1\",\"title\":\"Core Kernel\"}");
        var toolResult = await contributor.InvokeAsync(new BrainId("owner"), MarkdrawToolContributor.ComposeToolName, args.RootElement);
        Assert.Contains("<svg", toolResult.Replace("\\u003C", "<", StringComparison.OrdinalIgnoreCase), StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _revisionsCount) >= 1, "Expected intochat.markdraw.revisions >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeStorageMounts(InMemoryStorageMount cloud) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([new StorageMount($"{brain.Value}/cloud/default", "cloud", cloud)]);
    }

    private sealed class InMemoryStorageMount(string name) : IStorage
    {
        private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public bool ContainsFile(string path) => _files.ContainsKey(path);

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor(name, "cloud", new Quota(default, 0, null, false), ItemFlags.None));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([new Item(new ItemId(name), name, ItemKind.Folder, 0, DateTimeOffset.UnixEpoch, ItemFlags.None)]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<Item> Stat(ItemId id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
        {
            if (plan.Kind == WriteKind.WriteFile && plan.Name is not null && plan.Inline is { } data)
            {
                _files[plan.Name] = data.ToArray();
            }

            return Task.FromResult(new OperationId(Guid.NewGuid().ToString("N")));
        }

        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
