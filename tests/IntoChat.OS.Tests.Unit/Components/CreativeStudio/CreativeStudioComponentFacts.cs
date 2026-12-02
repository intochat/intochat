using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ArtCraftWasmBundleManager = IntoChat.CreativeStudio.ArtCraftWasmBundleManager;

namespace IntoChat.OS.Tests.Unit.Components.CreativeStudio;

public sealed class CreativeStudioComponentFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> CreativeStudioOperations
        => ScreenBaseline.Cases(typeof(CreativeStudioApp), os =>
        {
            os.RegisterCatalog();
            os.Register(typeof(CreativeStudioApp).Assembly);
        });

    [Theory, MemberData(nameof(CreativeStudioOperations))]
    public Task CreativeStudioScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public void CreativeStudioModule_registers_compiled_app_assembly_and_egress()
    {
        var services = new ServiceCollection();
        CreativeStudioModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var registrations = sp.GetServices<CompiledAppsRegistration>().ToArray();
        Assert.Contains(registrations, r => r.Assembly == typeof(CreativeStudioApp).Assembly);
        Assert.NotNull(sp.GetService<DigitalBrain.Capabilities.Http.IEgress>());
    }

    [Fact]
    public void CreativeStudioApp_AggregateExplorer_verifies_studio_multiplexing_and_rule_guards()
    {
        var graph = AggregateExplorer<CreativeStudioAppState>.ExploreScreen<CreativeStudioApp>(maxStates: 32);
        graph.EnsureHealthy();

        Assert.True(graph.IsHealthy);
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"photocraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"filmcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"vectorcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"deckcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"gridcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchExecutionMode(\"mcp\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("ToggleLayerByIndex(0)", StringComparison.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("unsupported_studio"));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_execution_mode"));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("layer_out_of_range"));
    }

    [Fact]
    public async Task CreativeStudioApp_multiplexes_all_17_studios_on_demand_without_dock_clutter()
    {
        Assert.Null(CreativeStudioApp.Bundle.Manifest.Dock);
        Assert.True(CreativeStudioApp.Bundle.Manifest.Studio);

        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();

        Assert.Equal("artcraft", installed.App.State.ActiveStudioId);
        Assert.Equal(17, ArtCraftCatalog.All.Count);
        Assert.Equal(17, CreativeStudioCatalog.All.Count);

        foreach (var studio in ArtCraftCatalog.All)
        {
            await installed.Request("switch-studio", new CreativeStudioSwitchStudio(studio.Id));
            Assert.Equal(studio.Id, installed.App.State.ActiveStudioId);
            Assert.Equal(studio.StaticWebPath, installed.App.State.WebUrl);
            Assert.Equal($"neuron://local/mcp/{studio.Id}", installed.App.State.McpEndpointUri);

            var wasmView = installed.App.Render();
            var wasmJson = JsonSerializer.Serialize(wasmView, RuntimeProtocol.OptionsFor(typeof(View)));
            Assert.Contains("\"kind\":\"webBrowser\"", wasmJson, StringComparison.Ordinal);
        }

        // Switching to mcp mode renders studio-specific native controls for PhotoCraft and FilmCraft.
        await installed.Request("switch-mode", new CreativeStudioSwitchMode("mcp"));
        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("photocraft"));
        var photoJson = JsonSerializer.Serialize(installed.App.Render(), RuntimeProtocol.OptionsFor(typeof(View)));
        Assert.Contains("preset-warm", photoJson, StringComparison.Ordinal);
        Assert.Contains("preset-cutout", photoJson, StringComparison.Ordinal);
        Assert.Contains("toggle-layer-0", photoJson, StringComparison.Ordinal);

        await installed.Request("toggle-layer", new CreativeStudioToggleLayer(LayerIndex: 0));
        Assert.StartsWith("[Hidden] ", installed.App.State.LayersOrTracks[0], StringComparison.Ordinal);

        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("filmcraft"));
        var filmJson = JsonSerializer.Serialize(installed.App.Render(), RuntimeProtocol.OptionsFor(typeof(View)));
        Assert.Contains("tool-razor", filmJson, StringComparison.Ordinal);
        Assert.Contains("tool-lumetri", filmJson, StringComparison.Ordinal);
        Assert.Contains("export-mp4", filmJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/work/hero-poster.psd", "photocraft")]
    [InlineData("/work/launch-cut.fcproj", "filmcraft")]
    [InlineData("/work/logo-mark.svg", "vectorcraft")]
    [InlineData("/work/q4-board.pptx", "deckcraft")]
    [InlineData("/work/forecast.xlsx", "gridcraft")]
    [InlineData("/work/spec.pdf", "pdfcraft")]
    [InlineData("/work/scene.glb", "solidcraft")]
    public async Task CreativeStudioApp_switches_active_studio_by_file_extension(string documentPath, string expectedStudioId)
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();

        await installed.Request("open", new CreativeStudioOpen(Document: documentPath));

        Assert.Equal(expectedStudioId, installed.App.State.ActiveStudioId);
        Assert.Equal(documentPath, installed.App.State.ActiveDocument);
    }

    [Fact]
    public async Task ArtCraftWasmBundleManager_reports_bundle_status_and_installs_over_IEgress()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "creative-studio-wasm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(WasmBundleStatus.Builtin, ArtCraftWasmBundleManager.GetBundleStatus("artcraft", tempRoot));
            Assert.Equal(WasmBundleStatus.Builtin, ArtCraftWasmBundleManager.GetBundleStatus("solidcraft", tempRoot));
            Assert.Equal(WasmBundleStatus.OnDemand, ArtCraftWasmBundleManager.GetBundleStatus("photocraft", tempRoot));

            var zipBytes = BuildSampleWasmZip("PhotoCraft WASM");
            var handler = new StubHttpHandler(zipBytes);
            var egress = new HandlerEgress(handler);

            var installed = await ArtCraftWasmBundleManager.EnsureInstalledAsync("photocraft", tempRoot, egress, Ct);
            Assert.True(installed.Installed);
            Assert.Equal(WasmBundleStatus.Cached, installed.Status);
            Assert.NotNull(installed.DirectoryPath);
            Assert.True(File.Exists(Path.Combine(installed.DirectoryPath!, "index.html")));
            Assert.Equal(WasmBundleStatus.Cached, ArtCraftWasmBundleManager.GetBundleStatus("photocraft", tempRoot));
            Assert.Equal(1, handler.CallCount);

            // Second call reads cache without hitting IEgress.
            var cached = await ArtCraftWasmBundleManager.EnsureInstalledAsync("photocraft", tempRoot, egress, Ct);
            Assert.True(cached.Installed);
            Assert.Equal(WasmBundleStatus.Cached, cached.Status);
            Assert.Equal(1, handler.CallCount);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void CreativeStudioExperience_exposes_canonical_descriptor_feature_spec_and_4_behavior_scripts()
    {
        var descriptor = CreativeStudioExperience.Descriptor;
        Assert.Equal("into-chat/creative-studio", descriptor.Id);
        Assert.Equal("Creative Studio", descriptor.Title);
        Assert.Equal(typeof(CreativeStudioApp), descriptor.AppScreenType);
        Assert.Equal("creative-studio", descriptor.AppBundle.Name);

        var featureSpec = descriptor.ReadFeatureSpec();
        Assert.Contains("Feature: Creative Studio Experience Pack", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@creative-director", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@brand-designer", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@motion-director", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@deck-producer", featureSpec, StringComparison.Ordinal);

        Assert.Equal(4, descriptor.Scripts.Count);
        string[] expectedHandles = ["@creative-director", "@brand-designer", "@motion-director", "@deck-producer"];
        Assert.Equal(expectedHandles, descriptor.Scripts.Select(static s => s.Handle));

        foreach (var script in descriptor.Scripts)
        {
            var source = script.ReadSource();
            Assert.False(string.IsNullOrWhiteSpace(source));
            Assert.Contains("Brain.On<ExperienceRequestRouted>", source, StringComparison.Ordinal);
            Assert.Equal(64, script.ComputeSha256().Length);
        }

        var brandSource = descriptor.Scripts.Single(static s => s.FileName == "brand-designer.cs").ReadSource();
        Assert.Contains("IMarkdrawCanvas", brandSource, StringComparison.Ordinal);

        var package = descriptor.ToAppPackage();
        Assert.Equal("into-chat/creative-studio", package.Key);
        Assert.Equal(5, package.SourceFiles.Length);
        Assert.Equal(64, package.Digest.Length);
    }

    private static byte[] BuildSampleWasmZip(string title)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("index.html");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write($"<!doctype html><html><head><title>{title}</title></head><body>{title}</body></html>");
        }

        return ms.ToArray();
    }

    private sealed class StubHttpHandler(byte[] payload) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            };
            return Task.FromResult(response);
        }
    }
}
