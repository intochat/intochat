using System.Text.Json;
using ArtCraft.Suite;
using Xunit;

namespace ArtCraft.Suite.Tests.Unit;

public sealed class ArtCraftSuiteWave4Facts : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"artcraft-w4-{Guid.NewGuid():N}");

    [Fact]
    public void Catalog_exposes_18_studios_including_sculta()
    {
        Assert.Equal(18, ArtCraftCatalog.All.Count);
        Assert.Equal(18, ArtCraftSuiteSoftware.AllStudioDescriptors.Count);
        var sculta = ArtCraftCatalog.Get("sculta");
        Assert.Equal("Sculta", sculta.Title);
        Assert.Equal("Headless B-Rep 3D CAD & Live glTF Viewport", sculta.Subtitle);
        Assert.Equal("sculta-cli", sculta.CliBinary);
        Assert.Equal("/work/part.glb", sculta.DefaultOutputDocument);
        Assert.Equal("sculta.generateGlb", sculta.DefaultCommandId);
        Assert.Contains(".sculta", sculta.SupportedExtensions);
        Assert.Contains(".glb", sculta.SupportedExtensions);
    }

    [Fact]
    public async Task GridCraft_evaluates_arithmetic_sum_avg_and_cell_refs_and_persists_state()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new ArtCraftHeadlessWorkspaceEngine(_tempRoot);
        await engine.ExecuteToolAsync("alice", "gridcraft", "sheet.setCell", "{\"cell\":\"A1\",\"value\":\"10\"}", ct);
        await engine.ExecuteToolAsync("alice", "gridcraft", "sheet.setCell", "{\"cell\":\"A2\",\"value\":\"20\"}", ct);
        var sumRes = await engine.ExecuteToolAsync("alice", "gridcraft", "sheet.setCell", "{\"cell\":\"A3\",\"formula\":\"=SUM(A1:A2)\"}", ct);
        var avgRes = await engine.ExecuteToolAsync("alice", "gridcraft", "sheet.evaluateFormula", "{\"formula\":\"=AVG(A1:A2)\"}", ct);
        var arithRes = await engine.ExecuteToolAsync("alice", "gridcraft", "sheet.evaluateFormula", "{\"formula\":\"=A3*2+5\"}", ct);

        Assert.Equal("30", sumRes.Data!["value"]);
        Assert.Equal("15", avgRes.Data!["value"]);
        Assert.Equal("65", arithRes.Data!["value"]);

        var stateJson = await engine.ReadStateJsonAsync("alice", "gridcraft", ct: ct);
        var doc = JsonSerializer.Deserialize(stateJson, ArtCraftStudioJsonContext.Default.ArtCraftStudioStateDocument);
        Assert.NotNull(doc);
        Assert.Equal("30", doc.ComputedValues["A3"]);
        Assert.True(File.Exists(engine.GetStateFilePath("alice", "gridcraft")));
    }

    [Fact]
    public async Task PhotoCraft_FigCraft_and_Sculta_execute_deterministically_headless()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new ArtCraftHeadlessWorkspaceEngine(_tempRoot);
        var photo = await engine.ExecuteToolAsync("bob", "photocraft", "layer.removeBackground", "{}", ct);
        var fig = await engine.ExecuteToolAsync("bob", "figcraft", "design.exportTokens", "{\"format\":\"w3c-dtcg\"}", ct);
        var sculta = await engine.ExecuteToolAsync("bob", "sculta", "sculta.generateGlb", "{\"primitive\":\"cylinder\"}", ct);

        Assert.True(photo.Ok);
        Assert.Equal("/work/portrait.nobg.png", photo.OutputPath);
        Assert.Equal("/work/design-system.tokens.json", fig.OutputPath);
        Assert.Equal("/work/part.glb", sculta.OutputPath);
        Assert.Equal("cylinder", sculta.Data!["primitive"]);
    }

    [Fact]
    public async Task Studio_falls_back_to_headless_when_autowake_times_out_and_publishes_update()
    {
        var bridge = new FakeStudioWindowBridge(activeSession: false, bridgeReadyAfterWake: false);
        var engine = new ArtCraftHeadlessWorkspaceEngine(_tempRoot);
        var studio = new ArtCraftStudio(mcpTools: null, windowBridge: bridge, headlessEngine: engine);

        var ct = TestContext.Current.CancellationToken;
        var raw = await studio.InvokeStudioToolAsync("sculta", "sculta.generateGlb", "{\"primitive\":\"torus\"}", ct);
        var result = JsonSerializer.Deserialize(raw, ArtCraftStudioJsonContext.Default.ArtCraftToolExecutionResult);

        Assert.NotNull(result);
        Assert.True(result.Ok);
        Assert.Equal(1, bridge.OpenWindowCalls);
        Assert.Equal(1, bridge.WaitReadyCalls);
        Assert.Equal(1, bridge.PublishedUpdates);

        var stateJson = await studio.ReadStudioStateJsonAsync("sculta", ct: ct);
        Assert.Contains("torus", stateJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Studio_invokes_webview_after_autowake_succeeds()
    {
        var bridge = new FakeStudioWindowBridge(activeSession: false, bridgeReadyAfterWake: true);
        var engine = new ArtCraftHeadlessWorkspaceEngine(_tempRoot);
        var studio = new ArtCraftStudio(mcpTools: null, windowBridge: bridge, headlessEngine: engine);

        var raw = await studio.InvokeStudioToolAsync("gridcraft", "sheet.setCell", "{\"cell\":\"B1\",\"value\":\"42\"}", TestContext.Current.CancellationToken);
        Assert.Equal("{\"from\":\"webview\"}", raw);
        Assert.Equal(1, bridge.OpenWindowCalls);
        Assert.Equal(1, bridge.WaitReadyCalls);
        Assert.Equal(1, bridge.InvokeCalls);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class FakeStudioWindowBridge(bool activeSession, bool bridgeReadyAfterWake) : IStudioWindowBridge
    {
        public int OpenWindowCalls { get; private set; }
        public int WaitReadyCalls { get; private set; }
        public int InvokeCalls { get; private set; }
        public int PublishedUpdates { get; private set; }

        public bool HasActiveSession(string brainId, string studioId) => activeSession;

        public Task OpenWindowAsync(string brainId, string appTarget, CancellationToken ct = default)
        {
            OpenWindowCalls++;
            return Task.CompletedTask;
        }

        public Task<bool> WaitForBridgeReadyAsync(string brainId, string studioId, TimeSpan timeout, CancellationToken ct = default)
        {
            WaitReadyCalls++;
            return Task.FromResult(bridgeReadyAfterWake);
        }

        public Task<string> InvokeAsync(string brainId, string studioId, string tool, string paramsJson, TimeSpan timeout, CancellationToken ct = default)
        {
            InvokeCalls++;
            return Task.FromResult("{\"from\":\"webview\"}");
        }

        public void PublishDocumentUpdated(string brainId, string studioId, string workspacePath)
            => PublishedUpdates++;
    }
}
