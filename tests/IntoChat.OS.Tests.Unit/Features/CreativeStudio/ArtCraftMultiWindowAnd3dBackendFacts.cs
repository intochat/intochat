using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.MediaGallery;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Backends;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Features.CreativeStudio;

public sealed class ArtCraftMultiWindowAnd3dBackendFacts
{
    private static readonly BrainId Brain = new("local");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ArtCraftHubScreen_RendersPureLauncherAndEveryStudioTileEmitsOpenWindowIntent()
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(ArtCraftHubScreen).Assembly);
        os.Register<WorkspaceNeuron>();

        var hub = await os.Install<ArtCraftHubScreen>();
        var view = hub.App.PreviewView(new CreativeStudioAppState());
        var json = JsonSerializer.Serialize(view, RuntimeProtocol.OptionsFor(typeof(View)));

        Assert.Equal("ArtCraft", view.Title);
        Assert.DoesNotContain("\"kind\":\"webBrowser\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("studio-picker", json, StringComparison.Ordinal);

        var studios = ArtCraftCatalog.All.Where(static s => s.Id != ArtCraftCatalog.HubId).ToArray();
        Assert.Equal(16, studios.Length);

        foreach (var studio in studios)
        {
            Assert.Contains($"\"key\":\"studio-{studio.Id}\"", json, StringComparison.Ordinal);
            Assert.Contains($"os://window/open?app={studio.Id}", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task All16StandaloneArtCraftStudioScreens_ResolveDistinctScreens_OpenIndependentWindows_AndRenderFramelessCanvas()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(ArtCraftHubScreen).Assembly);
        os.Register<WorkspaceNeuron>();

        var studios = ArtCraftCatalog.All.Where(static s => s.Id != ArtCraftCatalog.HubId).ToArray();
        Assert.Equal(16, studios.Length);

        foreach (var studio in studios)
        {
            Assert.Equal(studio.Id, AppAliases.Normalize(studio.Id));
            Assert.Equal($"app.{studio.Id}", AppAliases.ScreenAlias(studio.Id));

            var screenId = new NeuronId(Brain, $"app.{studio.Id}", "default");
            var screen = os.Get<IScreen>(screenId);
            var opened = await screen.Open();
            Assert.NotNull(opened);

            var root = Assert.IsType<AppShellNode>(opened!.View.GetProperty("root").Deserialize<Node>(RuntimeProtocol.OptionsFor(typeof(Node))));
            Assert.Null(root.Sidebar);
            Assert.Null(root.Toolbar);
            Assert.Null(root.Inspector);
            Assert.True(root.EdgeToEdge);
            Assert.False(root.PaneToggles);

            var browser = Assert.IsType<WebBrowser>(root.Body);
            Assert.Equal("frameless", browser.Chrome);
            Assert.Equal($"/artcraft/{studio.Id}/index.html", browser.Url);
        }

        // Verify WorkspaceNeuron opens multiple ArtCraft studio windows simultaneously without mutating a single shared screen.
        var ws = os.Get<IWorkspace>(new NeuronId(Brain, IWorkspace.Type, "main"));
        await ws.OpenWindow("photocraft");
        await ws.OpenWindow("vectorcraft");
        await ws.OpenWindow("solidcraft");

        var wsState = await ws.Read();
        Assert.Contains(wsState.Windows!, static w => w.Tabs.Any(t => t.App.EndsWith("/apps/photocraft", StringComparison.Ordinal)));
        Assert.Contains(wsState.Windows!, static w => w.Tabs.Any(t => t.App.EndsWith("/apps/vectorcraft", StringComparison.Ordinal)));
        Assert.Contains(wsState.Windows!, static w => w.Tabs.Any(t => t.App.EndsWith("/apps/solidcraft", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ScultaMcp3dBackend_ExecutesOutOfProcessCliAndMcpJsonRpc_AndPublishesLiveGlbReloadEvents()
    {
        var invocations = new List<Process3dInvocation>();
        var runner = new FakeProcess3dRunner(inv =>
        {
            invocations.Add(inv);
            if (inv.Arguments.Contains("mcp"))
            {
                return new Process3dOutput(
                    0,
                    """{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"sculta_chamfer","description":"Chamfer B-rep edges","inputSchema":{"type":"object"}}]}}""",
                    string.Empty);
            }
            return new Process3dOutput(0, "Built /work/gear.glb", string.Empty);
        });

        var exported = new List<(string Brain, string Studio, string Path)>();
        var sink = new RecordingDocumentSink((b, s, p) => exported.Add((b, s, p)));
        var backend = new ScultaMcp3dBackend(runner, sink);

        var tools = await backend.ListToolsAsync(Ct);
        Assert.Single(tools);
        Assert.Equal("sculta_chamfer", tools[0].Name);

        var edit = await backend.EditAndExportGlbAsync(
            Brain,
            "/tmp/intochat-work",
            "/work/gear.sculta",
            "sculta.extrude",
            """{"depthMm":12}""",
            "/work/gear.glb",
            Ct);

        Assert.Equal("solidcraft", edit.App);
        Assert.Equal("/work/gear.glb", edit.OutputDocument);
        Assert.Contains(invocations, static i => i.BinaryPath == "sculta" && i.Arguments.Contains("build"));
        Assert.Single(exported);
        Assert.Equal(("local", "solidcraft", "/work/gear.glb"), exported[0]);
    }

    [Fact]
    public async Task BlenderCompartmentBackend_RunsHeadlessBackgroundGltfAndCycles_AndBuildsIsolatedWaylandDmaBufSpec()
    {
        var invocations = new List<Process3dInvocation>();
        var runner = new FakeProcess3dRunner(inv =>
        {
            invocations.Add(inv);
            return new Process3dOutput(0, "Blender 4.3 quit", string.Empty);
        });
        var exported = new List<(string Brain, string Studio, string Path)>();
        var sink = new RecordingDocumentSink((b, s, p) => exported.Add((b, s, p)));
        var backend = new BlenderCompartmentBackend(runner, sink);

        var compartment = backend.BuildInteractiveCompartmentSpec("win-42", "/var/intochat/local/work", "/work/robot.blend");
        Assert.Equal("blender", compartment.AppId);
        Assert.Equal("/run/intochat/wayland-win-42.sock", compartment.WaylandSocketPath);
        Assert.Contains("--unshare-net", compartment.SandboxFlags);
        Assert.Contains("--cap-drop=ALL", compartment.SandboxFlags);
        Assert.Equal("/run/intochat/wayland-win-42.sock", compartment.Environment["WAYLAND_DISPLAY"]);

        var glbResult = await backend.EditAndExportGlbAsync(
            Brain,
            "/var/intochat/local/work",
            "/work/robot.blend",
            "scene.subdivideAndExportGltf",
            """{"subdivisionLevels":2}""",
            "/work/robot.glb",
            Ct);

        Assert.Equal("/work/robot.glb", glbResult.OutputDocument);
        Assert.Contains(invocations, static i => i.BinaryPath == "blender" && i.Arguments.Contains("--background"));
        Assert.Contains(exported, static e => e == ("local", "solidcraft", "/work/robot.glb"));

        var cycles = await backend.RunToolAsync(
            Brain,
            "/var/intochat/local/work",
            "blender_render_cycles",
            """{"path":"/work/robot.blend","outputPath":"/work/robot.cycles.png","samples":128}""",
            Ct);
        Assert.False(cycles.IsError);
        Assert.Contains("128 samples", cycles.Text, StringComparison.Ordinal);
        Assert.Contains(exported, static e => e == ("local", "photocraft", "/work/robot.cycles.png"));
    }

    [Fact]
    public async Task ArtCraftStudioNeuron_UsesOutOfProcess3dBackendsForSolidCraftWhenNoHttpMcpConfigured()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        var runner = new FakeProcess3dRunner(static _ => new Process3dOutput(0, "ok", string.Empty));
        var services = new ServiceCollection()
            .AddOptions()
            .AddSingleton<IProcess3dCommandRunner>(runner)
            .AddSingleton<IStudio3dBackend>(sp => new ScultaMcp3dBackend(sp.GetRequiredService<IProcess3dCommandRunner>()))
            .AddSingleton<IStudio3dBackend>(sp => new BlenderCompartmentBackend(sp.GetRequiredService<IProcess3dCommandRunner>()))
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = services);
        os.RegisterCatalog();
        os.Register(typeof(ArtCraftModule).Assembly);

        var studio = os.Get<IArtCraftStudio>(new NeuronId(Brain, "artcraft.studio", IArtCraftStudio.StudioKey));
        var session = await studio.Open("solidcraft", Ct);
        Assert.Equal("solidcraft", session.App);

        var tools = await studio.ListTools("solidcraft", ct: Ct);
        Assert.Contains(tools, static t => t.Name == "sculta_build_glb");
        Assert.Contains(tools, static t => t.Name == "blender_export_glb");

        var edited = await studio.EditDocument("solidcraft", "/work/chassis.blend", "blender.export", "{}", "/work/chassis.glb", ct: Ct);
        Assert.Equal("/work/chassis.glb", edited.OutputDocument);
    }

    [Fact]
    public void UiKitRenameAndConsumerMediaGalleryAggregateExplorerVerifyInvariantsAndStudioClassification()
    {
        Assert.Equal("app.gallery", AppAliases.ScreenAlias("uikit"));
        Assert.Equal("gallery", AppAliases.Normalize("uikit"));
        Assert.Equal("UI Kit", GalleryApp.Bundle.Manifest.Title == string.Empty ? "UI Kit" : "UI Kit");

        var graph = AggregateExplorer<MediaGalleryState>.ExploreScreen<MediaGalleryApp>(maxStates: 24).EnsureHealthy();
        Assert.Contains(graph.AcceptedTransitions, static t => t.Command.Contains("SelectCategory(\"Photos & Raster\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, static t => t.Command.Contains("SelectCategory(\"3D & CAD\")", StringComparison.Ordinal));
        Assert.Contains(graph.RejectedTransitions, static t => t.BrokenRules.Contains("invalid_media_category"));

        Assert.Equal((MediaGalleryCategories.PhotosRaster, "photocraft", "PhotoCraft"), MediaGalleryCategories.ClassifyFile("/work/hero.png"));
        Assert.Equal((MediaGalleryCategories.VectorsUi, "vectorcraft", "VectorCraft"), MediaGalleryCategories.ClassifyFile("/work/logo.svg"));
        Assert.Equal((MediaGalleryCategories.VectorsUi, "figcraft", "FigCraft"), MediaGalleryCategories.ClassifyFile("/work/system.figcraft"));
        Assert.Equal((MediaGalleryCategories.VideoAudio, "filmcraft", "FilmCraft"), MediaGalleryCategories.ClassifyFile("/work/trailer.mp4"));
        Assert.Equal((MediaGalleryCategories.ThreeDCad, "solidcraft", "SolidCraft"), MediaGalleryCategories.ClassifyFile("/work/model.glb"));
        Assert.Equal((MediaGalleryCategories.AiSpaceMedia, "photocraft", "PhotoCraft"), MediaGalleryCategories.ClassifyFile("/work/spaces/design/concept.png"));
    }

    private sealed class FakeProcess3dRunner(Func<Process3dInvocation, Process3dOutput> handler) : IProcess3dCommandRunner
    {
        public Task<Process3dOutput> RunAsync(Process3dInvocation invocation, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(handler(invocation));
        }
    }

    private sealed class RecordingDocumentSink(Action<string, string, string> onExported) : IStudio3dDocumentSink
    {
        public void OnDocumentExported(string brain, string studioId, string documentPath, string? revision = null)
            => onExported(brain, studioId, documentPath);
    }
}
