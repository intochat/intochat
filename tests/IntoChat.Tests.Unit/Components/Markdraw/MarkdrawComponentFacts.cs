using System.Text.Json;
using DigitalBrain;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.UI.Commands;
using IntoChat.UI.Controls;
using IntoChat.Units;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.Modules.Apps;
using IntoChat.Modules.UI.Controls;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Components.Markdraw;

public sealed class MarkdrawComponentFacts : IAsyncDisposable
{
    private static readonly BrainId Brain = new("markdraw-test");
    private readonly IDisposable _person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", Brain));
    private readonly TestHost _os = TestHost.Local();

    public MarkdrawComponentFacts()
    {
        _os.Register<CanvasNeuron>();
        _os.Register<DiffNeuron>();
        _os.Register<MarkdrawApp>();
    }

    public ValueTask DisposeAsync()
    {
        _person.Dispose();
        return _os.DisposeAsync();
    }

    [Fact]
    public async Task MarkdrawModule_registers_its_compiled_apps_and_resolves_in_FeatureCatalog()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new IntoChat.Host.Modules.ModuleInventory([IntoChat.BrainHost.BrainHostModule.Descriptor]));
        IntoChat.Studios.StudiosModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        Assert.Contains(IntoChat.BrainHost.BrainHostModule.Descriptor.Screens, static s => s.ScreenType == typeof(MarkdrawApp));

        var catalog = FeatureCatalog.From(sp);
        Assert.NotNull(await catalog.Find(ShippedApps.Publisher, MarkdrawApp.AppName));
    }

    [Fact]
    public async Task MarkdrawApp_mounts_canvas_control_child_without_legacy_ui_hint()
    {
        var parentId = new NeuronId(Brain, "app.markdraw", "preview");
        var view = await _os.Get<IScreen>(parentId).Read();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("\"refKind\":\"child\"", json, StringComparison.Ordinal);
        Assert.Contains("control.canvas", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"_ui\"", json, StringComparison.Ordinal);

        var childView = await _os.Get<IScreen>(parentId).ReadChild(MarkdrawApp.CanvasChildKey);
        Assert.NotNull(childView);
        var initialCanvas = childView.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web) as CanvasView;
        Assert.NotNull(initialCanvas);
        Assert.Equal(6, initialCanvas.Elements.Count);
        Assert.Equal(5, initialCanvas.Edges.Count);
    }

    [Fact]
    public void CanvasNeuron_ParseMarkdrawDsl_round_trips_fenced_markdraw_serializer_output()
    {
        const string fencedMarkdraw = """
            ---
            markdraw: 1
            background: "#0f172a"
            grid: 20
            name: "architecture.markdraw"
            ---

            ```markdraw
            frame id=os-frame "DigitalBrain OS" at 40,40 880x440 color=#475569
            rect id=ino-agent "Ino Assistant" at 80,110 220x80 text-color=#f8fafc fill=#1e1b4b color=#818cf8 rounded=12
            diamond id=chart-view "Interactive Charts" at 560,280 230x84 fill=#3b0764 color=#c084fc
            arrow id=e1 "patch-elements" from ino-agent@220,40 to chart-view@0,42 text-color=#f8fafc color=#10b981
            ```
            """;

        var (elements, edges) = CanvasNeuron.ParseMarkdrawDsl(fencedMarkdraw);

        Assert.Equal(3, elements.Count);
        Assert.Contains(elements, e => e.Id == "os-frame" && e.Shape == CanvasShape.Frame && e.Label == "DigitalBrain OS");
        Assert.Contains(elements, e => e.Id == "ino-agent" && e.Shape == CanvasShape.Rect && e.Label == "Ino Assistant" && (int)e.Width == 220);
        Assert.Contains(elements, e => e.Id == "chart-view" && e.Shape == CanvasShape.Diamond && e.Label == "Interactive Charts");
        var edge = Assert.Single(edges);
        Assert.Equal("ino-agent", edge.FromNodeId);
        Assert.Equal("chart-view", edge.ToNodeId);
        Assert.Equal("patch-elements", edge.Label);
    }

    [Fact]
    public async Task CanvasNeuron_supports_add_connect_optimistic_update_and_clear()
    {
        var parentId = new NeuronId(Brain, "app.markdraw", "default");
        var parent = _os.Get<IScreen>(parentId);
        Assert.NotNull(await parent.Read());

        await parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.addNode",
            JsonSerializer.SerializeToElement(new AddNode("n1", "rect", "API Gateway", 40, 80, 180, 64, "#38bdf8"), JsonSerializerOptions.Web)));

        await parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.addNode",
            JsonSerializer.SerializeToElement(new AddNode("n2", "ellipse", "Postgres", 320, 80, 160, 64, "#10b981"), JsonSerializerOptions.Web)));

        await parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.connectEdge",
            JsonSerializer.SerializeToElement(new ConnectEdge("e1", "n1", "n2", "SQL", true), JsonSerializerOptions.Web)));

        var missingEndpoint = await Assert.ThrowsAsync<ActivationRefusedException>(() => parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.connectEdge",
            JsonSerializer.SerializeToElement(new ConnectEdge("e-bad", "n1", "missing"), JsonSerializerOptions.Web))));
        Assert.Equal(CanvasRefusals.UnknownNode, missingEndpoint.Reason);

        var childId = new NeuronId(Brain, "control.canvas", ScreenExtensions.ChildAddress(parentId, MarkdrawApp.CanvasChildKey));
        var childView = await _os.Get<IScreen>(childId).Read();
        var canvasNode = childView!.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web) as CanvasView;
        Assert.NotNull(canvasNode);
        var currentRev = canvasNode.Revision;

        await parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.updateElement",
            JsonSerializer.SerializeToElement(new UpdateElement("n1", X: 110, Y: 140, ExpectedRevision: currentRev), JsonSerializerOptions.Web)));

        var conflict = await Assert.ThrowsAsync<ActivationRefusedException>(() => parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.updateElement",
            JsonSerializer.SerializeToElement(new UpdateElement("n1", X: 200, ExpectedRevision: currentRev), JsonSerializerOptions.Web))));
        Assert.Equal(CanvasRefusals.RevisionConflict, conflict.Reason);

        await parent.Dispatch(new Command(MarkdrawApp.CanvasChildKey, "control.clear"));
        var clearedView = await _os.Get<IScreen>(childId).Read();
        var clearedNode = clearedView!.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web) as CanvasView;
        Assert.NotNull(clearedNode);
        Assert.Empty(clearedNode.Elements);
        Assert.Empty(clearedNode.Edges);
    }

    [Fact]
    public void CanvasNeuron_imports_mermaid_flowchart_deterministically()
    {
        const string mermaid = """
            flowchart LR
            subgraph core [Core Services]
              A[Ingress] -->|HTTPS| B(Router)
              B -.-> C{Auth Check}
            end
            C -->|Allow| D((Database))
            """;

        var (elements, edges) = CanvasNeuron.ParseAndLayoutMermaid(mermaid);

        Assert.Contains(elements, e => e.Id == "frame-core" && e.Shape == CanvasShape.Frame && e.Label == "Core Services");
        Assert.Contains(elements, e => e.Id == "A" && e.Shape == CanvasShape.Rect && e.Label == "Ingress");
        Assert.Contains(elements, e => e.Id == "B" && e.Shape == CanvasShape.Rect && e.Label == "Router");
        Assert.Contains(elements, e => e.Id == "C" && e.Shape == CanvasShape.Diamond && e.Label == "Auth Check");
        Assert.Contains(elements, e => e.Id == "D" && e.Shape == CanvasShape.Ellipse && e.Label == "Database");

        Assert.Equal(3, edges.Count);
        Assert.Contains(edges, e => e.FromNodeId == "A" && e.ToNodeId == "B" && e.Label == "HTTPS");
        Assert.Contains(edges, e => e.FromNodeId == "B" && e.ToNodeId == "C");
        Assert.Contains(edges, e => e.FromNodeId == "C" && e.ToNodeId == "D" && e.Label == "Allow");

        var nodeA = elements.Single(e => e.Id == "A");
        var nodeD = elements.Single(e => e.Id == "D");
        Assert.True(nodeD.X > nodeA.X, "LR layout should advance downstream layers along +X.");
    }

    [Fact]
    public async Task CanvasNeuron_ImportMermaid_command_populates_positioned_nodes_and_edge_and_emits_CanvasSceneImported()
    {
        var parentId = new NeuronId(Brain, "app.markdraw", "mermaid-import");
        var parent = _os.Get<IScreen>(parentId);
        Assert.NotNull(await parent.Read());

        await parent.Dispatch(new Command(
            MarkdrawApp.CanvasChildKey,
            "control.importMermaid",
            JsonSerializer.SerializeToElement(new ImportMermaid("flowchart LR\n A[API] --> B[DB]"), JsonSerializerOptions.Web)));

        var childId = new NeuronId(Brain, "control.canvas", ScreenExtensions.ChildAddress(parentId, MarkdrawApp.CanvasChildKey));
        var childView = await _os.Get<IScreen>(childId).Read();
        var canvasNode = childView!.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web) as CanvasView;
        Assert.NotNull(canvasNode);
        Assert.Equal(2, canvasNode.Elements.Count);
        var api = Assert.Single(canvasNode.Elements, e => e.Id == "A" && e.Label == "API");
        var db = Assert.Single(canvasNode.Elements, e => e.Id == "B" && e.Label == "DB");
        Assert.True(db.X > api.X);
        var edge = Assert.Single(canvasNode.Edges);
        Assert.Equal("A", edge.FromNodeId);
        Assert.Equal("B", edge.ToNodeId);
        var emitted = Assert.Single(_os.Journal(Brain).Signals(childId).Select(s => s.Signal).OfType<CanvasSceneImported>());
        Assert.Equal(2, emitted.NodeCount);
        Assert.Equal(1, emitted.EdgeCount);
    }

    [Fact]
    public async Task DiffNeuron_renders_multi_file_diff_diagnostics_and_inline_comments()
    {
        var parentId = new NeuronId(Brain, "test.diff-parent", "main");
        _os.Register<DiffParent>();
        var parent = _os.Get<IScreen>(parentId);
        Assert.NotNull(await parent.Read());

        var files = new[]
        {
            new DiffFileEntry(
                "Auth/TokenService.cs",
                DiffFileChangeKind.Modified,
                2,
                1,
                [
                    new DiffHunkEntry("@@ -10,3 +10,4 @@",
                    [
                        new DiffLineEntry(DiffLineKind.Context, "public bool Validate(string token)", 10, 10),
                        new DiffLineEntry(DiffLineKind.Removed, "    return token.Length > 0;", 11, null),
                        new DiffLineEntry(DiffLineKind.Added, "    ArgumentException.ThrowIfNullOrWhiteSpace(token);", null, 11),
                        new DiffLineEntry(DiffLineKind.Added, "    return token.Length >= 32;", null, 12),
                    ]),
                ],
                [
                    new DiffDiagnosticEntry("CA1822", "Mark member as static", 10, DiffDiagnosticSeverity.Warning),
                ]),
            new DiffFileEntry(
                "Auth/TokenValidator.cs",
                DiffFileChangeKind.Added,
                2,
                0,
                [
                    new DiffHunkEntry("@@ -0,0 +1,2 @@",
                    [
                        new DiffLineEntry(DiffLineKind.Added, "namespace Auth;", null, 1),
                        new DiffLineEntry(DiffLineKind.Added, "public sealed class TokenValidator;", null, 2),
                    ]),
                ]),
        };

        await parent.Dispatch(new Command(
            "diff",
            "control.setDiff",
            JsonSerializer.SerializeToElement(new SetDiff(files, ReviewRound: 2, MaxRounds: 3, Verdict: "Passed"), JsonSerializerOptions.Web)));

        await parent.Dispatch(new Command(
            "diff",
            "control.addInlineComment",
            JsonSerializer.SerializeToElement(new AddInlineComment("Auth/TokenService.cs", 12, "@reviewer", "Looks clean."), JsonSerializerOptions.Web)));

        var childId = new NeuronId(Brain, "control.codeDiff", ScreenExtensions.ChildAddress(parentId, "diff"));
        var view = await _os.Get<IScreen>(childId).Read();
        var diffView = view!.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web) as CodeDiffView;
        Assert.NotNull(diffView);
        Assert.Equal(2, diffView.Files.Count);
        Assert.Equal(2, diffView.ReviewRound);
        Assert.Equal(3, diffView.MaxRounds);
        Assert.Equal(DiffVerdict.Passed, diffView.Verdict);
        Assert.Single(diffView.Comments);
        Assert.Equal("owner", diffView.Comments[0].Author);
        Assert.Equal("Looks clean.", diffView.Comments[0].Body);
        var commentSignal = Assert.Single(_os.Journal(Brain).Signals(childId).Select(s => s.Signal).OfType<DiffCommentAdded>());
        Assert.Equal("Auth/TokenService.cs", commentSignal.FilePath);
        Assert.Equal(12, commentSignal.LineNumber);
        Assert.Equal("owner", commentSignal.Author);
    }

    [Neuron("test.diff-parent")]
    private sealed class DiffParent : Screen<DiffParentState>
    {
        protected override View Render(DiffParentState state) => new("Diff", new Column([
            Child<IDiffControl, CodeDiffProps>("diff", new CodeDiffProps("PR Review")),
        ]));
    }

    private sealed record DiffParentState
    {
        public string Title { get; init; } = "Diff";
    }
}
