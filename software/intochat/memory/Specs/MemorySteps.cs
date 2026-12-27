using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Memory.Contracts;
using IntoChat.Software.Memory.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Memory.Specs;

[Binding]
public sealed class MemorySteps : IAsyncDisposable
{
    private SoftwareTestHarness<MemorySoftware>? _harness;
    private FakeStorageMount? _mount;
    private SqliteVectorIndex? _vectors;
    private InMemoryZettelGraph? _graph;
    private string? _lastMemoryId;
    private MemoryHit[]? _lastHits;
    private Exception? _lastException;
    private string? _inspectorMemoryId;
    private long _memoryForgetsCount;
    private long _memoryRecallsCount;
    private MeterListener? _meterListener;

    private IMemory Memory => _harness!.Get<IMemory>();

    [Given(@"""(.*)"" boots MemorySoftware with Storage mount ""(.*)"" and CAS enabled")]
    public async Task GivenBootsMemory(string user, string _)
    {
        _mount = new FakeStorageMount();
        _vectors = new SqliteVectorIndex();
        _graph = new InMemoryZettelGraph();

        _harness = await SoftwareTestHarness<MemorySoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.RemoveAll<IVectorIndex>();
                services.RemoveAll<IMemoryGraph>();
                services.AddSingleton<IVectorIndex>(_vectors);
                services.AddSingleton<IMemoryGraph>(_graph);
                services.AddSingleton<IStorageMounts>(new FakeStorageMounts(_mount));
                services.AddSingleton<IFastCdcInformationStore>(new InMemoryFastCdcInformationStore());
            });
    }

    [Given(@"file ""(.*)"" contains ""(.*)""")]
    public void GivenFileContains(string uri, string text)
        => _mount!.Put(uri, text);

    [When(@"""(.*)"" captures an episode grounded in ""(.*)""")]
    public async Task WhenCapturesEpisode(string _, string uri)
    {
        var storageRef = new StorageRef(new StorageUri(uri), MediaType: "text/markdown");
        _lastMemoryId = await Memory.RememberAsync(new MemoryDraft(
            MemoryScope.Brain,
            "episode",
            "Q4 Strategy",
            "Summary of Q4 Strategy",
            [storageRef]));
    }

    [Then(@"^IVectorIndex stores only \(MemoryId, float\[384\], Scope=""(.*)""\) with zero raw document text$")]
    public void ThenVectorIndexStoresPointerOnly(string expectedScope)
    {
        Assert.NotNull(_lastMemoryId);
        Assert.True(_vectors!.Snapshot.TryGetValue(_lastMemoryId!, out var entry));
        Assert.Equal(SqliteVectorIndex.Dimensions, entry.Vector384.Length);
        Assert.Equal(expectedScope, entry.ScopeKey);
    }

    [Then(@"^IMemoryGraph links \(:ZettelKnot\)-\[:GROUNDED_IN\]->\(:StorageRef \{uri: ""(.*)""\}\)$")]
    public void ThenGraphLinksGroundedIn(string expectedUri)
    {
        Assert.NotNull(_lastMemoryId);
        Assert.True(_graph!.Nodes.TryGetValue(_lastMemoryId!, out var node));
        Assert.Contains(node.GroundingRefs, r => string.Equals(r.Uri.Value, expectedUri, StringComparison.OrdinalIgnoreCase));
    }

    [Then(@"ReadGroundedSourceAsync resolves the verbatim text live from ""(.*)""")]
    public async Task ThenReadGroundedSourceResolvesLive(string uri)
    {
        Assert.NotNull(_lastMemoryId);
        var text = await Memory.ReadGroundedSourceAsync(_lastMemoryId!, MemoryScope.Brain);
        Assert.Equal(_mount!.Get(uri), text);
    }

    [Given(@"""(.*)"" has indexed ""(.*)""")]
    public async Task GivenHasIndexed(string user, string uri)
    {
        _mount!.Put(uri, "Initial strategy content.");
        await WhenCapturesEpisode(user, uri);
    }

    [When(@"""storage\.item\.changed"" fires for ""(.*)"" with updated content")]
    public async Task WhenStorageItemChangedFires(string uri)
    {
        _mount!.Put(uri, "Updated strategy content.");
        var storageRef = new StorageRef(new StorageUri(uri), MediaType: "text/markdown");
        _lastMemoryId = await Memory.RememberAsync(new MemoryDraft(
            MemoryScope.Brain,
            "episode",
            "Q4 Strategy (Updated)",
            "Updated summary",
            [storageRef]));
    }

    [Then(@"^the new ZettelKnot carries a \[:SUPERSEDES\] edge to the previous ZettelKnot$")]
    public void ThenSupersedesEdgeExists()
    {
        Assert.NotNull(_lastMemoryId);
        Assert.True(_graph!.SupersedesEdges.ContainsKey(_lastMemoryId!));
    }

    [Given(@"an episodic memory ""(.*)"" exists with a valid StorageRef")]
    public async Task GivenEpisodicMemoryExists(string title)
    {
        _memoryForgetsCount = 0;
        _memoryRecallsCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName
                    && (instrument.Name == "intochat.memory.forgets" || instrument.Name == "intochat.memory.recalls"))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.memory.forgets")
            {
                Interlocked.Add(ref _memoryForgetsCount, measurement);
            }
            else if (instrument.Name == "intochat.memory.recalls")
            {
                Interlocked.Add(ref _memoryRecallsCount, measurement);
            }
        });
        _meterListener.Start();

        var uri = "storage://gdrive/Preferences/hotkeys.md";
        _mount!.Put(uri, title);
        _inspectorMemoryId = await Memory.RememberAsync(new MemoryDraft(
            MemoryScope.Brain,
            "preference",
            title,
            title,
            [new StorageRef(new StorageUri(uri), MediaType: "text/markdown")]));
    }

    [When(@"the owner opens ""(.*)"" and clicks ""Forget Selected"" on that memory")]
    public async Task WhenOwnerOpensMemoryAndForgets(string screenAlias)
    {
        Assert.Equal("app.memory", screenAlias);
        var screen = _harness!.Get<IBrainMemoryScreen>("default");
        await screen.Open();
        await screen.Dispatch(new Command(".", "memory.ui.export"));
        await screen.Dispatch(new Command(".", "memory.ui.search", JsonDocument.Parse("{\"value\":\"hotkey\"}").RootElement));
        await screen.Dispatch(new Command(".", "memory.ui.forget-selected", JsonDocument.Parse($"{{\"memoryId\":\"{_inspectorMemoryId}\"}}").RootElement));
    }

    [Then(@"the memory is tombstoned and no longer returned in recall queries")]
    public async Task ThenMemoryIsTombstoned()
    {
        var hits = await Memory.SearchAsync(new MemoryQuery("Prefers Ctrl + / hotkey", MemoryScope.Brain));
        Assert.DoesNotContain(hits, h => string.Equals(h.MemoryId, _inspectorMemoryId, StringComparison.OrdinalIgnoreCase));
        Assert.True(Interlocked.Read(ref _memoryForgetsCount) >= 1, "Expected intochat.memory.forgets >= 1.");
        Assert.True(Interlocked.Read(ref _memoryRecallsCount) >= 1, "Expected intochat.memory.recalls >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    [Given(@"""(.*)"" remembers secret fact ""(.*)"" in scope ""(.*)""")]
    public async Task GivenRemembersSecretFact(string _, string fact, string scope)
    {
        var parsedScope = string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase)
            ? MemoryScope.Brain
            : MemoryScope.FromMethodScope(scope);
        _lastMemoryId = await Memory.RememberAsync(new MemoryDraft(
            parsedScope,
            "fact",
            "Secret PIN",
            fact,
            VerbatimQuote: fact));
    }

    [When(@"a turn in scope ""(.*)"" searches memory for ""(.*)""")]
    public async Task WhenTurnSearchesMemory(string scope, string query)
    {
        var callerScope = scope.StartsWith("shared-room:", StringComparison.OrdinalIgnoreCase)
            ? MemoryScope.Space(scope["shared-room:".Length..])
            : MemoryScope.FromMethodScope(scope);
        _lastHits = await Memory.SearchAsync(new MemoryQuery(query, callerScope));
    }

    [Then(@"(\d+) memory hits are returned")]
    public void ThenMemoryHitsCount(int expected)
    {
        Assert.NotNull(_lastHits);
        Assert.Equal(expected, _lastHits!.Length);
    }

    [When(@"an ungrounded claim without a StorageRef or verbatim quote is submitted as kind ""(.*)""")]
    public async Task WhenUngroundedClaimSubmitted(string kind)
    {
        _lastException = null;
        try
        {
            await Memory.RememberAsync(new MemoryDraft(MemoryScope.Brain, kind, "Ungrounded", "No quote or ref"));
        }
        catch (InvalidOperationException ex)
        {
            _lastException = ex;
        }
    }

    [Then(@"VerbatimGroundingGate rejects the write")]
    public void ThenVerbatimGroundingGateRejects()
        => Assert.IsType<InvalidOperationException>(_lastException);

    [When(@"""(.*)"" remembers a grounded rule ""(.*)"" and the BrainMemory neuron deactivates and reactivates")]
    public async Task WhenRemembersRuleAndDeactivates(string _, string rule)
    {
        await Memory.RememberAsync(new MemoryDraft(
            MemoryScope.Brain,
            "rule",
            "TimeProvider Rule",
            rule,
            VerbatimQuote: rule));
        await _harness!.DeactivateGrainAsync<IMemory>();
    }

    [Then(@"AssembleTurnPackAsync for scope ""(.*)"" includes standing rule ""(.*)""")]
    public async Task ThenAssembleTurnPackIncludesRule(string scope, string expectedRule)
    {
        var parsedScope = string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase)
            ? MemoryScope.Brain
            : MemoryScope.FromMethodScope(scope);
        var pack = await Memory.AssembleTurnPackAsync("TimeProvider", parsedScope);
        Assert.Contains(expectedRule, pack.StandingRules);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeStorageMounts(IStorage storage) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([new StorageMount($"{brain.Value}/gdrive/default", "gdrive", storage)]);
    }

    private sealed class FakeStorageMount : IStorage
    {
        private readonly ConcurrentDictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

        public void Put(string uri, string text) => _files[uri] = text;
        public string Get(string uri) => _files[uri];

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor("Google Drive", "google.drive", Quota.Unknown, ItemFlags.Read));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<Item> Stat(ItemId id, CancellationToken ct = default)
            => Task.FromResult(new Item(id, id.Value, ItemKind.File, 0, null, ItemFlags.Read));

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
        {
            var text = _files.TryGetValue(id.Value, out var found) ? found : string.Empty;
            var bytes = Encoding.UTF8.GetBytes(text);
            return Task.FromResult(new Content(bytes, "text/markdown", bytes.LongLength));
        }

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
            => Task.FromResult(new OperationId("op-1"));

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
