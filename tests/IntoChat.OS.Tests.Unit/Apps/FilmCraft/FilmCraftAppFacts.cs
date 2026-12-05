using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.FilmCraft;

public sealed class FilmCraftAppFacts
{
    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> FilmCraftOperations
        => ScreenBaseline.Cases(typeof(CreativeStudioApp), os =>
        {
            os.RegisterCatalog();
            os.Register(typeof(CreativeStudioApp).Assembly);
        });

    [Theory, MemberData(nameof(FilmCraftOperations))]
    public Task FilmCraftStudioBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public async Task FilmCraftScenariosPass()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var screen = os.Get<IScreen>(new NeuronId(new BrainId("test"), "app.creative-studio", "default"));
        Assert.NotNull(await screen.Read());
    }

    [Fact]
    public async Task FilmCraftWithoutConnectedMcpFailsHonestlyWithoutProceduralPngOrFakeCli()
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();

        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("filmcraft"));
        Assert.Equal("wasm-ui", installed.App.State.ExecutionMode);
        Assert.Equal("/artcraft/filmcraft/index.html", installed.App.State.WebUrl);

        await installed.Request("run-command", new CreativeStudioRunCommand("sequence.exportMp4", null, "filmcraft", "/work/clip.fcproj", "mcp"));
        Assert.Contains("not connected", installed.App.State.Status, StringComparison.OrdinalIgnoreCase);

        var renderedJson = System.Text.Json.JsonSerializer.Serialize(installed.App.Render(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("data:image/png;base64,", renderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("filmcraft-cli", renderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("18083", renderedJson, StringComparison.Ordinal);
    }
}
