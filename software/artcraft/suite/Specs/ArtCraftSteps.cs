using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Tools;
using System.Buffers.Binary;
using System.Text;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;
using Reqnroll;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

[Binding]
public sealed class ArtCraftSteps : IAsyncDisposable
{
    private SoftwareTestHarness<ArtCraftSuiteSoftware>? _harness;
    private InMemoryFastCdcInformationStore? _cas;
    private StudioToolResult? _lastResult;

    [Given(@"""(.*)"" boots ArtCraftSuiteSoftware with workspace storage")]
    public async Task GivenBootsArtCraft(string user)
    {
        _cas = new InMemoryFastCdcInformationStore();
        _harness = await SoftwareTestHarness<ArtCraftSuiteSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IFastCdcInformationStore>(_cas));
                services.Replace(ServiceDescriptor.Singleton<IStorageMounts>(new EmptyStorageMounts()));
                services.Replace(ServiceDescriptor.Singleton<ISoftwareMcpToolProvider>(new NoOpMcpToolProvider()));
            });
    }

    [When(@"""(.*)"" invokes ""(.*)"" on ""(.*)"" for ""(.*)""")]
    public async Task WhenInvokesTool(string user, string tool, string studioId, string uri)
    {
        var studio = _harness!.Get<IArtCraftStudio>($"{user}/{studioId}");
        _lastResult = await studio.InvokeToolAsync(tool, new StorageRef(new StorageUri(uri)));
    }

    [Then(@"the output StorageRef contains computed formula totals and emits StudioDocumentUpdated")]
    public async Task ThenOutputContainsComputedTotals()
    {
        Assert.NotNull(_lastResult);
        Assert.True(_lastResult!.Succeeded);
        Assert.NotNull(_lastResult.OutputDocument.ContentCid);
        var bytes = await _cas!.ReadAllAsync(_lastResult.OutputDocument.ContentCid!.Value);
        Assert.NotNull(bytes);
        var text = Encoding.UTF8.GetString(bytes!);
        Assert.Contains("Total,30", text, StringComparison.Ordinal);
        Assert.Contains(_harness!.EmittedSignals<StudioDocumentUpdated>(), s => s.StudioId == "gridcraft");
    }

    [Then(@"the output StorageRef starts with binary glTF 2\.0 magic bytes 0x46546C67")]
    public async Task ThenOutputStartsWithGltfMagic()
    {
        Assert.NotNull(_lastResult);
        Assert.True(_lastResult!.Succeeded);
        Assert.NotNull(_lastResult.OutputDocument.ContentCid);
        var bytes = await _cas!.ReadAllAsync(_lastResult.OutputDocument.ContentCid!.Value);
        Assert.NotNull(bytes);
        Assert.True(bytes!.Length >= 12);
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        Assert.Equal(0x46546C67u, magic);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    internal sealed class EmptyStorageMounts : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([]);
    }

    internal sealed class NoOpMcpToolProvider : ISoftwareMcpToolProvider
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

[GrainType("test.artcraft.webview-bridge")]
internal sealed class TestWebViewBridge : Neuron, IWebViewBridge
{
    public Task<bool> HasActiveSessionAsync(string studioId, CancellationToken ct = default)
        => Task.FromResult(false);

    public Task OpenStudioWindowAsync(string appTarget, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<bool> WaitForReadyAsync(string studioId, TimeSpan timeout, CancellationToken ct = default)
        => Task.FromResult(false);

    public Task<string> InvokeDomToolAsync(string studioId, string tool, string paramsJson, TimeSpan timeout, CancellationToken ct = default)
        => Task.FromResult("{}");

    public Task<StudioSaveResult> SaveActiveDocumentAsync(string studioId, string? saveAsPath, TimeSpan timeout, CancellationToken ct = default)
        => Task.FromResult(new StudioSaveResult(false, studioId, saveAsPath ?? string.Empty, 0, null, 0));

    public Task NotifyDocumentUpdatedAsync(string studioId, StorageRef documentRef, CancellationToken ct = default)
        => Task.CompletedTask;
}
