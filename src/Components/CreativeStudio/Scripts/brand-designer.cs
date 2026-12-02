using System.Text.Json;
using DigitalBrain;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.UI.Controls;

// @brand-designer: visual identity, vector & raster composition via CreativeStudio + IMarkdrawCanvas moodboards.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("brand-designer" or "brand"))
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Brand identity and moodboard" : routed.Text.Trim();
    var conversation = Brain.Get<IConversation>(IConversation.KeyOf(routed.Id));
    var engine = Brain.Get<IArtCraftEngine>("apps/artcraft-engine");

    var vectorOutcome = await engine.Execute("vectorcraft", "path.booleanUnion", "{\"precision\":3}", "/work/brand-mark.svg", "mcp");
    var rasterOutcome = await engine.Execute("photocraft", "preset.warm", "{\"temperature\":18,\"contrast\":8}", "/work/portrait.png", "mcp");

    var canvas = Brain.Get<IMarkdrawCanvas>("creative-studio-moodboard");
    await canvas.Dispatch(new Command(".", "control.clear"));
    await canvas.Dispatch(new Command(
        ".",
        "control.addNode",
        JsonSerializer.SerializeToElement(
            new AddNode("mood-brief", "frame", $"Moodboard: {brief}", 40, 40, 620, 260, "#6366F1"),
            JsonSerializerOptions.Web)));
    await canvas.Dispatch(new Command(
        ".",
        "control.addNode",
        JsonSerializer.SerializeToElement(
            new AddNode("mood-vector", "rect", $"VectorCraft: {vectorOutcome.OutputDocument}", 70, 100, 240, 76, "#F59E0B"),
            JsonSerializerOptions.Web)));
    await canvas.Dispatch(new Command(
        ".",
        "control.addNode",
        JsonSerializer.SerializeToElement(
            new AddNode("mood-raster", "rect", $"PhotoCraft: {rasterOutcome.OutputDocument}", 360, 100, 240, 76, "#06B6D4"),
            JsonSerializerOptions.Web)));
    await canvas.Dispatch(new Command(
        ".",
        "control.connectEdge",
        JsonSerializer.SerializeToElement(
            new ConnectEdge("mood-link", "mood-vector", "mood-raster", "Brand System", Directed: true),
            JsonSerializerOptions.Web)));

    await conversation.PostReply(
        "brand-designer",
        $"Brand identity & Markdraw moodboard updated for \"{brief}\": VectorCraft ({vectorOutcome.Summary}) + PhotoCraft ({rasterOutcome.Summary}).",
        ct: ct);
}
