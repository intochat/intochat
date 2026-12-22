using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Invocation;
using IntoChat.OS.Kernel;
using IntoChat.OS.Testing;
using IntoChat.OS.UI;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Apps.Usage;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.UI;

public sealed class StudioAndCraftReactorFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void DataStudioAggregateExplorerVerifiesChartKindsAndEmptyDatasetExportGuards()
    {
        var graph = AggregateExplorer<DataStudioAppState>.ExploreScreen<DataStudioApp>(maxStates: 24);
        graph.EnsureHealthy();

        Assert.True(graph.IsHealthy);
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchChart(\"line\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchChart(\"pie\")", StringComparison.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_chart_kind"));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("dataset_empty"));
    }

    [Fact]
    public void UsageAggregateExplorerVerifiesBudgetCapInvariantsAndRefusesNonPositiveBudget()
    {
        var graph = AggregateExplorer<UsageAppState>.ExploreScreen<UsageApp>(maxStates: 16);
        graph.EnsureHealthy();

        Assert.True(graph.IsHealthy);
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("ApplyBudgetCap(10000000)", StringComparison.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("non_positive_budget"));
    }

    [Fact]
    public void CreativeStudioAndMarkdrawExplorersVerifyAllCreativeAggregates()
    {
        var studioGraph = AggregateExplorer<CreativeStudioAppState>.ExploreScreen<PhotoCraftStudioScreen>(maxStates: 32).EnsureHealthy();
        Assert.Contains(studioGraph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"photocraft\")", StringComparison.Ordinal));
        Assert.Contains(studioGraph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"filmcraft\")", StringComparison.Ordinal));
        Assert.Contains(studioGraph.AcceptedTransitions, t => t.Command.Contains("SwitchExecutionMode(\"mcp\")", StringComparison.Ordinal));
        Assert.Contains(studioGraph.AcceptedTransitions, t => t.Command.Contains("ToggleLayerByIndex(0)", StringComparison.Ordinal));
        Assert.Contains(studioGraph.RejectedTransitions, t => t.BrokenRules.Contains("unsupported_studio"));
        Assert.Contains(studioGraph.RejectedTransitions, t => t.BrokenRules.Contains("layer_out_of_range"));
        Assert.Contains(studioGraph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_execution_mode"));

        var markdrawGraph = AggregateExplorer<MarkdrawAppState>.ExploreScreen<MarkdrawApp>(maxStates: 24).EnsureHealthy();
        Assert.Contains(markdrawGraph.AcceptedTransitions, t => t.Command.Contains("SwitchTemplate(\"pipeline\")", StringComparison.Ordinal));
        Assert.Contains(markdrawGraph.RejectedTransitions, t => t.BrokenRules.Contains("unsupported_template"));
        Assert.Contains(markdrawGraph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_export_format"));
    }

    [Fact]
    public async Task All16StandaloneArtCraftStudioProfilesRenderCleanStudioAppShellInWasmAndNativeMcpModes()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(PhotoCraftStudioScreen).Assembly);
        var studios = IntoChat.OS.Modules.ArtCraft.ArtCraftCatalog.All
            .Where(static d => !string.Equals(d.Id, IntoChat.OS.Modules.ArtCraft.ArtCraftCatalog.HubId, StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(16, studios.Length);

        foreach (var descriptor in studios)
        {
            var initialState = CreativeStudioAppState.For(descriptor.Id);
            Assert.Equal("wasm-ui", initialState.ExecutionMode);

            var screenType = typeof(PhotoCraftStudioScreen).Assembly.GetTypes()
                .Single(t => !t.IsAbstract && typeof(ArtCraftStudioScreen).IsAssignableFrom(t)
                    && t.GetCustomAttributes(typeof(NeuronAttribute), inherit: false).OfType<NeuronAttribute>()
                        .Any(a => a.Type == $"app.{descriptor.Id}"));
            var screenInstance = (ArtCraftStudioScreen)ActivatorUtilities.CreateInstance(os.Services, screenType);

            var wasmView = screenInstance.PreviewView(initialState);
            var wasmJson = JsonSerializer.Serialize(wasmView, RuntimeProtocol.OptionsFor(typeof(View)));
            Assert.Contains("\"kind\":\"webBrowser\"", wasmJson, StringComparison.Ordinal);

            var mcpView = screenInstance.PreviewView(initialState with { ExecutionMode = "mcp" });
            var json = JsonSerializer.Serialize(mcpView, RuntimeProtocol.OptionsFor(typeof(View)));
            Assert.Contains("\"kind\":\"appShell\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("data:image/png;base64,", json, StringComparison.Ordinal);
            Assert.DoesNotContain("-cli", json, StringComparison.Ordinal);
            Assert.DoesNotContain("1808", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"kind\":\"webBrowser\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"surfaceKind\":\"acrylic\"", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CalculatorDataStudioPhotoCraftAndMarkdrawInteractiveKitCommandsWorkEndToEnd()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(DataStudioApp).Assembly);
        os.Register(typeof(PhotoCraftStudioScreen).Assembly);
        os.Register(typeof(MarkdrawApp).Assembly);
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        var brain = new BrainId("test");

        // DataStudio: export buttons guarded when empty; SwitchChart("line") activates cleanly; no Mono SQL text
        var dataId = new NeuronId(brain, "app.data", "main");
        var data = os.Get<IScreen>(dataId);
        var d0 = (await data.Open())!;
        Assert.False(FindNodeByKey(d0.View, "export-csv").GetProperty("enabled").GetBoolean());
        Assert.False(FindNodeByKey(d0.View, "diagram-in-markdraw").GetProperty("enabled").GetBoolean());

        await data.Click("line");
        await os.Idle();
        var dataState = (await ((IBrainObserver)os).State(dataId, Ct))!.Value
            .Deserialize<DataStudioAppState>(RuntimeProtocol.OptionsFor(typeof(DataStudioAppState)))!;
        Assert.Equal("line", dataState.ChartKind);

        var sampleRendered = DataStudioViewRenderer.Render(dataState with { ActiveQuery = "SELECT Stage, SUM(Amount) FROM deals" });
        var sampleJson = JsonSerializer.Serialize(sampleRendered, RuntimeProtocol.OptionsFor(typeof(View)));
        Assert.DoesNotContain("\"mono\":true", sampleJson, StringComparison.Ordinal);

        var studioId = new NeuronId(brain, "app.photocraft", "main");
        var studio = os.Get<IScreen>(studioId);
        _ = (await studio.Open())!;
        await studio.Request(new CreativeStudioSwitchMode("mcp"));
        await os.Idle();
        _ = (await studio.Open())!;
        await studio.Click("toggle-layer-0");
        await os.Idle();
        var studioState = (await ((IBrainObserver)os).State(studioId, Ct))!.Value
            .Deserialize<CreativeStudioAppState>(RuntimeProtocol.OptionsFor(typeof(CreativeStudioAppState)))!;
        Assert.Equal("photocraft", studioState.ActiveStudioId);
        Assert.Contains(0, studioState.HiddenLayerIndices!);

        var mdId = new NeuronId(brain, "app.markdraw", "main");
        var md = os.Get<IScreen>(mdId);
        var m0 = (await md.Open())!;
        await md.Click("tpl-pipeline");
        await os.Idle();
        var mdState = (await ((IBrainObserver)os).State(mdId, Ct))!.Value
            .Deserialize<MarkdrawAppState>(RuntimeProtocol.OptionsFor(typeof(MarkdrawAppState)))!;
        Assert.Equal("/work/pipeline-flow.markdraw", mdState.ActiveDocument);
        Assert.Equal(2, mdState.Revision);
    }

    private static JsonElement FindNodeByKey(JsonElement root, string key)
    {
        var stack = new Stack<JsonElement>([root]);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur.ValueKind == JsonValueKind.Object)
            {
                if (cur.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key)
                {
                    return cur;
                }

                foreach (var prop in cur.EnumerateObject())
                {
                    if (prop.Name is not ("emit" or "args"))
                    {
                        stack.Push(prop.Value);
                    }
                }
            }
            else if (cur.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in cur.EnumerateArray())
                {
                    stack.Push(item);
                }
            }
        }

        throw new KeyNotFoundException($"Node with key '{key}' not found in view JSON.");
    }
}
