using System.Diagnostics.Metrics;
using System.Text;
using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

[Binding]
public sealed class ArtCraftHostBridgeSteps : IAsyncDisposable
{
    private SoftwareTestHarness<ArtCraftSuiteSoftware>? _harness;
    private InMemoryFastCdcInformationStore? _cas;
    private string? _tempDir;
    private string? _leasedFilePath;
    private string? _studioId;
    private StudioSaveResult? _saveResult;
    private byte[]? _initialBytes;
    private byte[]? _updatedBytes;
    private string? _hubJson;
    private MeterListener? _meterListener;
    private long _saveLatencySamples;
    private long _opensCount;

    [Given(@"a leased document ""(.*)"" is opened in ArtCraftStudio ""(.*)""")]
    public async Task GivenLeasedDocumentOpened(string fileName, string studioId)
    {
        _studioId = studioId;
        _tempDir = Path.Combine(Path.GetTempPath(), $"artcraft-bridge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _leasedFilePath = Path.Combine(_tempDir, fileName);
        _initialBytes = Encoding.UTF8.GetBytes("{\"schema\":\"figcraft-v5\",\"revision\":1}");
        await File.WriteAllBytesAsync(_leasedFilePath, _initialBytes);

        _meterListener?.Dispose();
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "intochat.artcraft.save_latency_ms")
            {
                Interlocked.Increment(ref _saveLatencySamples);
            }
        });
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.artcraft.opens")
            {
                Interlocked.Add(ref _opensCount, measurement);
            }
        });
        _meterListener.Start();

        _cas = new InMemoryFastCdcInformationStore();
        _harness = await SoftwareTestHarness<ArtCraftSuiteSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IFastCdcInformationStore>(_cas));
                services.Replace(ServiceDescriptor.Singleton<IStorageMounts>(new EmptyStorageMounts()));
                services.Replace(ServiceDescriptor.Singleton<ISoftwareMcpToolProvider>(new NoOpMcpToolProvider()));
            });

        var studio = _harness.Get<IArtCraftStudio>($"alice/{studioId}");
        _ = await studio.OpenDocumentAsync(new StorageRef(new StorageUri($"storage://local/{_leasedFilePath.Replace('\\', '/')}")));
    }

    [When(@"the studio emits ""(.*)"" with updated bytes")]
    public async Task WhenStudioEmitsSave(string _)
    {
        _updatedBytes = Encoding.UTF8.GetBytes("{\"schema\":\"figcraft-v5\",\"revision\":2,\"savedBy\":\"craft-web-host\"}");
        var studio = _harness!.Get<IArtCraftStudio>($"alice/{_studioId}");
        _saveResult = await studio.SaveLeasedDocumentAsync(_leasedFilePath!, _updatedBytes, saveId: "save-1", saveAs: false);
    }

    [Then(@"the leased document is updated atomically in-place and FastCDC rollback CID is recorded")]
    public async Task ThenLeasedDocumentUpdatedAndRollbackRecorded()
    {
        Assert.NotNull(_saveResult);
        Assert.True(_saveResult!.Succeeded);
        Assert.Equal(_leasedFilePath, _saveResult.FilePath);
        Assert.False(string.IsNullOrWhiteSpace(_saveResult.RollbackCid));

        var onDisk = await File.ReadAllBytesAsync(_leasedFilePath!);
        Assert.Equal(_updatedBytes, onDisk);
        Assert.Empty(Directory.GetFiles(_tempDir!, "*.tmp.*"));

        var rollbackBytes = await _cas!.ReadAllAsync(new ShardCid(_saveResult.RollbackCid!));
        Assert.Equal(_initialBytes, rollbackBytes);

        var snapshot = await _harness!.Get<IArtCraftStudio>($"alice/{_studioId}").ReadStateAsync();
        Assert.True(snapshot.RollbackCount >= 1);
    }

    [Then(@"""(.*)"" is confirmed and ArtCraft save latency telemetry is recorded")]
    public void ThenSavedConfirmedAndTelemetryRecorded(string _)
    {
        Assert.Equal("save-1", _saveResult!.SaveId);
        Assert.True(Interlocked.Read(ref _saveLatencySamples) >= 1);
        Assert.True(Interlocked.Read(ref _opensCount) >= 1);
    }

    [When(@"the owner opens ""(.*)""")]
    public async Task WhenOwnerOpensArtCraftHub(string screenAlias)
    {
        Assert.Equal("app.artcraft", screenAlias);
        var state = new InMemoryPersistentState<ArtCraftHubState>();
        var hub = new ArtCraftHubScreen(state, IntoChat.Testing.TestSovereignHome.Temporary());
        await hub.On(new ArtCraftHubOpen("all"));
        _hubJson = ViewValidation.Serialize(hub.Render()).Replace("\\u00B7", "·", StringComparison.OrdinalIgnoreCase);

        await hub.On(new ArtCraftRecordRecentFile("figcraft", @"E:\intochat\design\demo.figcraft", "Saved via craft-web-host"));
        await hub.On(new ArtCraftSetTab("recent"));
        var recentJson = ViewValidation.Serialize(hub.Render());
        Assert.Contains("demo.figcraft", recentJson, StringComparison.Ordinal);
        Assert.Contains("Open in FigCraft", recentJson, StringComparison.Ordinal);
    }

    [Then(@"the ArtCraft Hub shows ""(.*)"", ""(.*)"", ""(.*)"", and 0 EmptyState nodes")]
    public void ThenArtCraftHubShows(string tab1, string tab2, string badge)
    {
        Assert.NotNull(_hubJson);
        Assert.Contains(tab1, _hubJson, StringComparison.Ordinal);
        Assert.Contains(tab2, _hubJson, StringComparison.Ordinal);
        Assert.Contains(badge, _hubJson, StringComparison.Ordinal);
        Assert.Contains("assets/brands/artcraft/figcraft.png", _hubJson, StringComparison.Ordinal);
        Assert.Contains("assets/brands/artcraft/gridcraft.png", _hubJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"emptyState\"", _hubJson, StringComparison.Ordinal);
    }

    [Then(@"ArtCraftSettingsContributor registers under SettingsSectionId\.ArtCraft")]
    public void ThenSettingsContributorRegisters()
    {
        var contributor = new ArtCraftSettingsContributor();
        var schema = contributor.DescribeSettings();
        Assert.Equal(SettingsSectionId.ArtCraft, schema.Section);
        Assert.Contains(schema.Fields, static f => f.Key == "artcraft.direct_ctrl_s");
    }

    public async ValueTask DisposeAsync()
    {
        _meterListener?.Dispose();
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }

        if (_tempDir is not null && Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); }
            catch (IOException) { }
        }
    }

    private sealed class EmptyStorageMounts : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([]);
    }

    private sealed class NoOpMcpToolProvider : ISoftwareMcpToolProvider
    {
        public IReadOnlyList<SoftwareDescriptor> ListMcpSoftware() => [];

        public Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
            SoftwareId softwareId,
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SoftwareMcpToolInfo>>([]);

        public Task<SoftwareMcpCallResult> InvokeToolAsync(
            SoftwareId softwareId,
            string toolName,
            string argumentsJson = "{}",
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult(new SoftwareMcpCallResult(false, string.Empty, "MCP not configured in unit spec."));
    }
}
