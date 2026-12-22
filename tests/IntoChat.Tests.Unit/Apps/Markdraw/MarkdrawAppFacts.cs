using DigitalBrain;
using IntoChat.Testing;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.Apps;
using IntoChat.Modules.UI;
using IntoChat.UI;

namespace IntoChat.Apps.Tests.Unit.Markdraw;

public sealed class MarkdrawAppFacts
{
    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> MarkdrawOperations
        => ScreenBaseline.Cases(
            typeof(MarkdrawApp),
            os => os.RegisterCatalog().Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly));

    [Theory, MemberData(nameof(MarkdrawOperations))]
    public Task MarkdrawBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public async Task MarkdrawBddScenarioPasses()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var services = TestUiStateGraphExplorer.Services();
        await using var os = TestHost.Local(o => o.Services = services);
        os.RegisterCatalog();
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        os.Register(typeof(MarkdrawApp).Assembly);
        var screen = os.Get<IScreen>(new NeuronId(new BrainId("test"), "app.markdraw", "default"));
        Assert.NotNull(await screen.Read());
    }

    [Fact]
    public async Task MarkdrawCoDrawingPreservesUserStrokesAndExports()
    {
        await using var services = TestUiStateGraphExplorer.Services();
        await using var os = TestHost.Local(o => o.Services = services);
        os.RegisterCatalog();
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);

        var markdraw = await os.Install<MarkdrawApp>();

        await markdraw.Request("open", new MarkdrawOpen("/work/architecture.markdraw"));
        Assert.Equal("/work/architecture.markdraw", markdraw.App.State.ActiveDocument);
        Assert.NotEmpty(markdraw.App.State.Elements);

        // Simulate user drawing a freehand stroke on the Markdraw canvas in the UI
        var userScene = markdraw.App.State.Content.Replace(
            "arrow data-engine -> markdraw-studio \"from-data\" color=#38bdf8",
            "arrow data-engine -> markdraw-studio \"from-data\" color=#38bdf8\nfreedraw id=user-sketch-1 color=#f59e0b",
            StringComparison.Ordinal);

        await markdraw.Request("sync-scene", new MarkdrawSyncScene(userScene, "/work/architecture.markdraw", "markdraw"));
        Assert.Contains(markdraw.App.State.Elements, e => e.Id == "user-sketch-1" && e.Kind == "freedraw");

        // Simulate Ino co-drawing on the same canvas via patch-elements
        await markdraw.Request("patch-elements", new MarkdrawPatchElements(
            Prompt: "Add \"Vector Store\" connected to data-engine",
            AddOrUpdateDsl: "rect \"Vector Store\" id=vector-store at 650,410 size 220x80 fill=#064e3b color=#10b981 rounded=10\narrow data-engine -> vector-store \"Embeddings\" color=#10b981",
            Document: "/work/architecture.markdraw"));

        // Both the user's freehand stroke AND Ino's patched node/arrow must coexist
        Assert.Contains(markdraw.App.State.Elements, e => e.Id == "user-sketch-1" && e.Kind == "freedraw");
        Assert.Contains(markdraw.App.State.Elements, e => e.Id == "vector-store" && e.Label == "Vector Store");
        Assert.Contains(markdraw.App.State.Elements, e => e.Kind == "arrow" && e.FromId == "data-engine" && e.ToId == "vector-store");

        Assert.Contains("freedraw id=user-sketch-1", markdraw.App.State.Content, StringComparison.Ordinal);
        Assert.Contains("id=vector-store", markdraw.App.State.Content, StringComparison.Ordinal);

        // A nested export path keeps its folder (the old files service flattened it to the file name).
        await markdraw.Request("export", new MarkdrawExport("excalidraw", "/work/diagrams/architecture.excalidraw"));
        Assert.Equal("/work/diagrams/architecture.excalidraw", markdraw.App.State.LastExportPath);
        await markdraw.Request("export", new MarkdrawExport("svg", "/work/architecture.svg"));
        Assert.Equal("/work/architecture.svg", markdraw.App.State.LastExportPath);
    }

    [Fact]
    public void MarkdrawAppState_AggregateExplorer_UnfoldsHealthyStateGraphAndRuleGuards()
    {
        var graph = AggregateExplorer<MarkdrawAppState>.ExploreScreen<MarkdrawApp>(maxStates: 48).EnsureHealthy();

        Assert.True(graph.IsHealthy, string.Join("\n", graph.Violations));
        Assert.Empty(graph.Violations);
        Assert.Contains(graph.States, s => s.State.ActiveTool == "select");
        Assert.Contains(graph.States, s => s.State.ActiveTool == "rect");
        Assert.Contains(graph.States, s => s.State.ActiveTool == "diamond");
        Assert.Contains(graph.States, s => s.State.ActiveTool == "arrow");
        Assert.Contains(graph.States, s => s.State.ZoomPercent == 150);
        Assert.Contains(graph.States, s => s.State.ActiveLayer == 2);
        Assert.Contains(graph.States, s => s.State.ActiveDocument == "/work/pipeline-flow.markdraw");
        Assert.Contains(graph.States, s => s.State.SelectedElementId == "rect-api-gateway");

        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_tool", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("zoom_out_of_bounds", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("layer_out_of_bounds", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_shape_kind", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("empty_shape_label", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("unsupported_template", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_export_format", StringComparer.Ordinal));

        Assert.Contains("digraph MarkdrawAppState", graph.ToDot(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkdrawDomainRules_EnforceToolShapeEmptyDiagramZoomLayerAndExportGuards()
    {
        var initial = new MarkdrawAppState();

        var badTool = initial.SelectTool("laser");
        Assert.True(badTool.IsRefused);
        Assert.Contains("invalid_tool", badTool.Rejection!.Rules);

        var badShape = initial.AddShape("hexagon", "Node");
        Assert.True(badShape.IsRefused);
        Assert.Contains("invalid_shape_kind", badShape.Rejection!.Rules);

        var emptyLabel = initial.AddShape("rect", "   ");
        Assert.True(emptyLabel.IsRefused);
        Assert.Contains("empty_shape_label", emptyLabel.Rejection!.Rules);

        var addedShape = initial.AddShape("diamond", "Auth Gate");
        Assert.True(addedShape.IsAccepted);
        Assert.Contains(addedShape.Next!.Elements, e => e.Id == "diamond-auth-gate" && e.Kind == "diamond");

        var zoomLow = initial.SetZoom(10);
        Assert.True(zoomLow.IsRefused);
        Assert.Contains("zoom_out_of_bounds", zoomLow.Rejection!.Rules);

        var zoomHigh = initial.SetZoom(500);
        Assert.True(zoomHigh.IsRefused);
        Assert.Contains("zoom_out_of_bounds", zoomHigh.Rejection!.Rules);

        var layerLow = initial.SelectLayer(0);
        Assert.True(layerLow.IsRefused);
        Assert.Contains("layer_out_of_bounds", layerLow.Rejection!.Rules);

        var layerHigh = initial.SelectLayer(9);
        Assert.True(layerHigh.IsRefused);
        Assert.Contains("layer_out_of_bounds", layerHigh.Rejection!.Rules);

        var badTemplate = initial.SwitchTemplate("unknown");
        Assert.True(badTemplate.IsRefused);
        Assert.Contains("unsupported_template", badTemplate.Rejection!.Rules);

        var badExport = initial.RecordExport("bmp", "/work/out.bmp");
        Assert.True(badExport.IsRefused);
        Assert.Contains("invalid_export_format", badExport.Rejection!.Rules);

        var emptyCanvas = initial with { Elements = [] };
        var emptyExport = emptyCanvas.RecordExport("svg", "/work/out.svg");
        Assert.True(emptyExport.IsRefused);
        Assert.Contains("canvas_empty", emptyExport.Rejection!.Rules);

        await using var os = TestHost.Local().RegisterCatalog().Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        var markdraw = await os.Install<MarkdrawApp>();
        var baselineElementsCount = markdraw.App.State.Elements.Length;

        await markdraw.Request("sync-scene", new MarkdrawSyncScene("   ", "/work/architecture.markdraw", "markdraw"));
        Assert.NotNull(markdraw.App.LastRejection);
        Assert.Contains("empty_diagram_scene", markdraw.App.LastRejection!.Rules);
        Assert.Equal(baselineElementsCount, markdraw.App.State.Elements.Length);

        await markdraw.Request("export", new MarkdrawExport("bmp", "/work/architecture.bmp"));
        Assert.NotNull(markdraw.App.LastRejection);
        Assert.Contains("invalid_export_format", markdraw.App.LastRejection!.Rules);

        var renderedJson = System.Text.Json.JsonSerializer.Serialize(markdraw.App.Render());
        Assert.Contains("Canvas rule refused command", renderedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkdrawApp_UiIntrospector_UnfoldsCleanAccordantStateGraphAndDot()
    {
        var brain = new BrainId("markdraw-introspect");
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", brain));
        await using var services = TestUiStateGraphExplorer.Services();
        await using var os = TestHost.Local(o => o.Services = services);
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        os.Register<AgentContextNeuron>();
        os.Register<UiIntrospectorNeuron>();

        var introspector = os.Get<IUiIntrospector>(IUiIntrospector.NeuronIdOf(brain));
        var snapshot = await introspector.ExploreStateGraph(typeof(MarkdrawApp).FullName!, maxStates: 48);

        Assert.True(snapshot.IsHealthy, string.Join("\n", snapshot.Violations));
        Assert.Empty(snapshot.Violations);
        Assert.True(snapshot.States.Length >= 8);
        Assert.Contains(snapshot.Transitions, t => t.Accepted);
        Assert.Contains(snapshot.Transitions, t => !t.Accepted && t.BrokenRules.Contains("invalid_tool", StringComparer.Ordinal));
        Assert.Contains(snapshot.Transitions, t => !t.Accepted && t.BrokenRules.Contains("zoom_out_of_bounds", StringComparer.Ordinal));
        Assert.Contains(snapshot.Transitions, t => !t.Accepted && t.BrokenRules.Contains("layer_out_of_bounds", StringComparer.Ordinal));
        Assert.Contains("digraph MarkdrawAppState", snapshot.Dot, StringComparison.Ordinal);
    }
}
