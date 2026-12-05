using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.PhotoCraft;

public sealed class PhotoCraftAppFacts
{
    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> PhotoCraftOperations
        => ScreenBaseline.Cases(typeof(CreativeStudioApp), os =>
        {
            os.RegisterCatalog();
            os.Register(typeof(CreativeStudioApp).Assembly);
        });

    [Theory, MemberData(nameof(PhotoCraftOperations))]
    public Task PhotoCraftStudioBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public async Task PhotoCraftScenariosPass()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("test", "test", new BrainId("local")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();
        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("photocraft"));
        var initial = installed.App.Render();
        Assert.NotNull(initial);
        var initialJson = System.Text.Json.JsonSerializer.Serialize(initial, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Contains("\"chrome\":\"frameless\"", initialJson, StringComparison.Ordinal);
        Assert.Contains("\"edgeToEdge\":true", initialJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PhotoCraftWithoutConnectedMcpFailsHonestlyWithoutProceduralPngOrFakeCli()
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();
        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("photocraft"));

        Assert.Equal("wasm-ui", installed.App.State.ExecutionMode);
        Assert.Equal("/artcraft/photocraft/index.html", installed.App.State.WebUrl);
        Assert.Equal(string.Empty, installed.App.State.PreviewDataUrl);

        // 1. Open without MCP backend leaves PreviewDataUrl empty (no procedural PNG)
        await installed.Request("open", new CreativeStudioOpen("photocraft", "/work/portrait.png", "wasm-ui"));
        Assert.Equal(string.Empty, installed.App.State.PreviewDataUrl);
        Assert.Empty(installed.App.State.History);

        // 2. Remove background / apply-preset without connected MCP server fails honestly without inventing edits
        await installed.Request("apply-preset", new CreativeStudioApplyPreset("cutout", "photocraft", "/work/portrait.png", "wasm-ui"));
        Assert.Equal(string.Empty, installed.App.State.PreviewDataUrl);
        Assert.Empty(installed.App.State.History);
        Assert.Contains("not connected", installed.App.State.Status, StringComparison.OrdinalIgnoreCase);

        await installed.Request("apply-preset", new CreativeStudioApplyPreset("warm", "photocraft", "/work/portrait.png", "wasm-ui"));
        Assert.Equal(string.Empty, installed.App.State.PreviewDataUrl);
        Assert.Empty(installed.App.State.History);
        Assert.Contains("not connected", installed.App.State.Status, StringComparison.OrdinalIgnoreCase);

        // 3. Local UI layer visibility toggle & control surface still operate honestly
        await installed.Request("toggle-layer", new CreativeStudioToggleLayer(LayerIndex: 0));
        Assert.Contains(0, installed.App.State.HiddenLayerIndices!);
        Assert.StartsWith("[Hidden] ", installed.App.State.LayersOrTracks[0], StringComparison.Ordinal);

        // In default wasm-ui mode, renders fullscreen frameless WebBrowser
        var wasmJson = System.Text.Json.JsonSerializer.Serialize(installed.App.Render(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Contains("\"chrome\":\"frameless\"", wasmJson, StringComparison.Ordinal);
        Assert.Contains("\"edgeToEdge\":true", wasmJson, StringComparison.Ordinal);

        // Switching to mcp mode renders the native layer sidebar & presets
        await installed.Request("switch-mode", new CreativeStudioSwitchMode("mcp"));
        var renderedJson = System.Text.Json.JsonSerializer.Serialize(installed.App.Render(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Contains("toggle-layer-0", renderedJson, StringComparison.Ordinal);
        Assert.Contains("preset-warm", renderedJson, StringComparison.Ordinal);
        Assert.Contains("preset-cutout", renderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("data:image/png;base64,", renderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("photocraft-cli", renderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("18082", renderedJson, StringComparison.Ordinal);

        await installed.Request("toggle-layer", new CreativeStudioToggleLayer(LayerIndex: 0));
        Assert.DoesNotContain(0, installed.App.State.HiddenLayerIndices!);
        Assert.False(installed.App.State.LayersOrTracks[0].StartsWith("[Hidden] ", StringComparison.Ordinal));
    }
}
