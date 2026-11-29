using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.CustomerResearcher;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Markdraw;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Apps.Tests.Unit;

// The Apps assembly is AOT-compatible: its JSON goes through source-generated contexts and JSON nodes instead of reflection over
// anonymous types. Each fact writes the same value the reflection way it used to be written and proves the text is unchanged.
public sealed class AppsJsonParityFacts
{
    private const string Tricky = "Ana's \"plan\" <b>&</b> é — ✓\n";

    private static readonly MarkdrawElementSummary[] Elements =
    [
        new("a", "rect", "API " + Tricky, 10, 20, 160, 80, Color: "#fff"),
        new("b", "FromId", "calls", 0, 0, 0, 0, FromId: "a", ToId: "c"),
        new("c", "ellipse", "DB", 300, 20, 120, 80),
    ];

    [Fact]
    public void Markdraw_canvas_metadata_keeps_its_json()
    {
        string[] drawings = ["arch.md", Tricky];
        var card = MarkdrawSceneEngine.BuildMarkdrawCanvasCard("k", "Title " + Tricky, "arch.md", "markdraw", "content " + Tricky, 3, "ready", Elements, drawings);

        var legacy = JsonSerializer.Serialize(new
        {
            _ui = "markdraw",
            key = "k",
            title = "Title " + Tricky,
            activeDocument = "arch.md",
            format = "markdraw",
            content = "content " + Tricky,
            revision = 3,
            status = "ready",
            lastExportPath = (string?)null,
            height = 560,
            workspaceDrawings = drawings,
            elements = Elements.Select(e => new
            {
                id = e.Id,
                kind = e.Kind,
                label = e.Label,
                x = e.X,
                y = e.Y,
                width = e.Width,
                height = e.Height,
                fromId = e.FromId,
                toId = e.ToId,
                color = e.Color,
            }).ToArray(),
        });

        Assert.Equal(legacy, card.Body);
    }

    [Fact]
    public void Markdraw_excalidraw_export_keeps_its_json()
    {
        var legacy = JsonSerializer.Serialize(new
        {
            type = "excalidraw",
            version = 2,
            source = "neuron://local/apps/markdraw",
            elements = Elements.Select(e => new Dictionary<string, object?>
            {
                ["id"] = e.Id,
                ["type"] = e.Kind switch { "rect" => "rectangle", "FromId" => "arrow", _ => e.Kind },
                ["x"] = e.X,
                ["y"] = e.Y,
                ["width"] = e.Width,
                ["height"] = e.Height,
                ["strokeColor"] = e.Color ?? "#10b981",
                ["backgroundColor"] = "#1e293b",
                ["text"] = e.Label,
                ["fromId"] = e.FromId,
                ["toId"] = e.ToId,
            }).ToArray(),
            appState = new { viewBackgroundColor = "#0f172a", gridSize = 20 },
        }, new JsonSerializerOptions { WriteIndented = true });

        Assert.Equal(legacy, MarkdrawSceneEngine.RenderExcalidrawJson(Elements));
    }

    [Theory]
    [InlineData("""{"count":2}""")]
    [InlineData("[1,2]")]
    [InlineData("not json " + Tricky)]
    [InlineData("")]
    public void Replay_hop_snapshot_keeps_its_json(string payload)
    {
        var at = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
        TraceHop[] steps = [new(7, "app.x/default", "x.changed", "app.x/default", "cause-1", 0, at, payload, null)];

        object legacyPayload = string.IsNullOrWhiteSpace(payload) ? string.Empty : payload.StartsWith("not json", StringComparison.Ordinal) ? payload : JsonDocument.Parse(payload).RootElement.Clone();
        var legacy = JsonSerializer.Serialize(new LegacyHopSnapshot(1, 7, "x.changed", "app.x/default", "cause-1", at.ToString("O", System.Globalization.CultureInfo.InvariantCulture), legacyPayload), JsonSerializerOptions.Web);

        Assert.Equal(legacy, ReplayScript.StateJsonAt(steps, 0));
    }

    [Fact]
    public void Code_orchestration_view_round_trips_through_the_ino_context()
    {
        var view = new CodeOrchestrationView("flow-1", "Build " + Tricky, FlowStatus.Completed, "return 1;", ["IWeb"],
            new CodeOrchestrationResult("ok", "Done", [new("report.md", "markdown", "# Hi")], [new("tokens", 12.5, "k")]), null, "plan-1", LiveViewPath: "/live");
        var json = JsonSerializer.Serialize(view, JsonSerializerOptions.Web);

        Assert.Equal(json, JsonSerializer.Serialize(view, InoJson.Default.CodeOrchestrationView));
        var read = JsonSerializer.Deserialize(json, InoJson.Default.CodeOrchestrationView);
        Assert.Equal(json, JsonSerializer.Serialize(read, JsonSerializerOptions.Web));
        Assert.Equal("done", InoCards.FromCodeOrchestrationResult(json)?.Status);
    }

    [Fact]
    public void Connection_payloads_keep_their_json()
    {
        var payload = new Dictionary<string, string>(StringComparer.Ordinal) { ["auth_kind"] = "pat", ["repository"] = "owner/repo", ["webhookSecret"] = Tricky };

        Assert.Equal(JsonSerializer.Serialize(payload), JsonSerializer.Serialize(payload, SettingsJson.Default.DictionaryStringString));
    }

    [Theory]
    [InlineData("Acme")]
    [InlineData(Tricky)]
    public void Customer_cells_keep_their_json(string value)
    {
        var cell = JsonSerializer.Serialize(value, CustomerResearcherJson.Default.String);

        Assert.Equal(JsonSerializer.Serialize(value), cell);
        Assert.Equal(value, JsonSerializer.Deserialize(cell, CustomerResearcherJson.Default.String));
        Assert.Equal(86.4, JsonSerializer.Deserialize("86.4", CustomerResearcherJson.Default.Double));
    }

    [Fact]
    public void Gallery_event_log_and_showcase_commands_keep_their_json()
    {
        Signal[] signals = [new CardMoved("ship", "done", 1), new ValueChanged(0.5), new Submitted(new Dictionary<string, string> { ["name"] = Tricky })];
        foreach (var signal in signals)
        {
            Assert.Equal(JsonSerializer.Serialize(signal, signal.GetType(), JsonSerializerOptions.Web), RuntimeProtocol.SerializeToElement(signal, signal.GetType()).GetRawText());
        }

        var command = new GalleryShowcaseCommand("card", "Shipped", """{"id":"ship"}""");
        Assert.Equal(JsonSerializer.Serialize(command, JsonSerializerOptions.Web), JsonSerializer.Serialize(command, GalleryJson.Default.GalleryShowcaseCommand));
    }

    private sealed record LegacyHopSnapshot(long EventIndex, long Sequence, string Signal, string Publisher, string Cause, string At, object Payload);
}
