using System.Text.Json;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.UI.Controls;

// @brand-designer: synthesizes warm DESIGN.md visual identity via ILLM, IArtCraftEngine, and IMarkdrawCanvas.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not "brand-designer")
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Brand identity and moodboard" : routed.Text.Trim();
    var direction = await Brain.Get<ILLM>().Ask(
        $"Synthesize a brand identity direction (palette, typography, mark, hero visual) for: {brief}",
        "You are @brand-designer. Use warm DESIGN.md colors (#C96442 terracotta, #D97706 amber, #3D7A5A sage, #5C564F warm ink).",
        cancellationToken: ct);

    var engine = Brain.Get<IArtCraftEngine>("apps/artcraft-engine");
    var vectorOutcome = await engine.Execute("vectorcraft", "path.booleanUnion", "{\"precision\":3,\"accent\":\"#C96442\"}", "/work/brand-mark.svg", "mcp");
    var rasterOutcome = await engine.Execute("photocraft", "preset.warm", "{\"temperature\":18,\"contrast\":8,\"accent\":\"#D97706\"}", "/work/portrait.png", "mcp");

    var canvas = Brain.Get<IMarkdrawCanvas>("creative-studio-moodboard");
    await canvas.Dispatch(new Command(".", "control.clear"));

    (string Id, string Shape, string Label, double X, double Y, double W, double H, string Color)[] nodes =
    [
        ("mood-brief", "frame", $"Moodboard: {brief}", 40, 40, 620, 260, "#5C564F"),
        ("mood-vector", "rect", $"VectorCraft: {vectorOutcome.OutputDocument}", 70, 100, 240, 76, "#C96442"),
        ("mood-raster", "rect", $"PhotoCraft: {rasterOutcome.OutputDocument}", 360, 100, 240, 76, "#D97706"),
        ("mood-palette", "rect", "Warm Palette: #C96442 · #D97706 · #3D7A5A", 70, 200, 530, 64, "#3D7A5A"),
    ];
    foreach (var n in nodes)
    {
        var payload = JsonSerializer.SerializeToElement(new AddNode(n.Id, n.Shape, n.Label, n.X, n.Y, n.W, n.H, n.Color), JsonSerializerOptions.Web);
        await canvas.Dispatch(new Command(".", "control.addNode", payload));
    }

    await canvas.Dispatch(new Command(
        ".",
        "control.connectEdge",
        JsonSerializer.SerializeToElement(new ConnectEdge("mood-link", "mood-vector", "mood-raster", "Brand System", Directed: true), JsonSerializerOptions.Web)));

    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
        "brand-designer",
        $"Brand identity & moodboard updated for \"{brief}\" ({direction}): VectorCraft ({vectorOutcome.Summary}) + PhotoCraft ({rasterOutcome.Summary}).",
        ct: ct);
}
