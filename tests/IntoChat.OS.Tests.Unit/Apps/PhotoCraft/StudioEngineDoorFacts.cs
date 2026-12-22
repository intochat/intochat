using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Access;
using IntoChat.OS.Testing;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.PhotoCraft;

// A studio screen has one door to execution: the ArtCraft engine neuron, which the grant filter admits. A refusal there is the
// result the screen shows; the screen never runs the command some other way. The retired native-linux mode reads as mcp.
public sealed class StudioEngineDoorFacts
{
    private const string Refusal = "Studio requires a valid grant or binding to access 'apps.artcraft-engine'.";

    private static TestOS RefusingTheEngine()
    {
        var services = new ServiceCollection().AddSingleton<IAccessAdmissionStage>(new RefuseEngine()).BuildServiceProvider();
        var os = TestOS.Local(options => options.Services = services);
        os.RegisterCatalog();
        os.Register(typeof(PhotoCraftStudioScreen).Assembly);
        return os;
    }

    [Fact]
    public async Task ARefusedEngineCallIsWhatPhotoCraftShowsAndNothingRunsAroundIt()
    {
        await using var os = RefusingTheEngine();
        var installed = await os.Install<PhotoCraftStudioScreen>();

        await installed.Request("apply-preset", new CreativeStudioApplyPreset("cutout", "photocraft", "/work/portrait.png", "mcp"));

        Assert.Contains(Refusal, installed.App.State.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("not connected", installed.App.State.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(installed.App.State.History);
        Assert.Equal(string.Empty, installed.App.State.PreviewDataUrl);
    }

    [Fact]
    public async Task ARefusedEngineCallIsWhatFilmCraftShows()
    {
        await using var os = RefusingTheEngine();
        var installed = await os.Install<FilmCraftStudioScreen>();

        await installed.Request("run-command", new CreativeStudioRunCommand("sequence.exportMp4", null, "filmcraft", "/work/clip.fcproj", "mcp"));

        Assert.Contains(Refusal, installed.App.State.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("not connected", installed.App.State.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NativeLinuxReadsAsMcpWithoutRewritingTheStoredValue()
    {
        Assert.Equal(ArtCraftEngineRunner.McpMode, ArtCraftEngineRunner.NormalizeMode("native-linux"));
        Assert.Equal(CreativeStudioModes.McpMode, CreativeStudioAppState.For("photocraft", "native-linux").ExecutionMode);

        // A stored screen state still naming native-linux renders the mcp view and leaves the value as it was.
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(PhotoCraftStudioScreen).Assembly);
        var photo = await os.Install<PhotoCraftStudioScreen>();
        var film = await os.Install<FilmCraftStudioScreen>();

        var stored = CreativeStudioAppState.For("photocraft", "mcp") with { ExecutionMode = "native-linux" };
        var json = JsonSerializer.Serialize(photo.App.PreviewView(stored), IntoChat.OS.Invocation.RuntimeProtocol.OptionsFor(typeof(IntoChat.OS.UI.View)));
        Assert.Contains("\"kind\":\"appShell\"", json, StringComparison.Ordinal);
        Assert.Contains("MCP Server (photocraft-mcp)", json, StringComparison.Ordinal);
        Assert.DoesNotContain("mode-native-linux", json, StringComparison.Ordinal);
        Assert.Equal("native-linux", stored.ExecutionMode);

        // A command sent from it goes to the engine as mcp.
        await film.Request("run-command", new CreativeStudioRunCommand("sequence.exportMp4", null, "filmcraft", "/work/clip.fcproj", "native-linux"));
        Assert.Equal(CreativeStudioModes.McpMode, film.App.State.ExecutionMode);
        Assert.Contains("MCP server 'filmcraft-mcp' is not connected", film.App.State.Status, StringComparison.Ordinal);
    }

    // Stands in for the grant filter refusing the studio's call to the engine.
    private sealed class RefuseEngine : IAccessAdmissionStage
    {
        public ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
            => target.Type == "apps.artcraft-engine" ? throw new UnauthorizedAccessException(Refusal) : ValueTask.CompletedTask;
    }
}
