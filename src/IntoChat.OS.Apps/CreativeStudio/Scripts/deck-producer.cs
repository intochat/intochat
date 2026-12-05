using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

// @deck-producer: generates slide outline via ILLM and compiles DeckCraft, DesignCraft, and PdfCraft outputs.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not "deck-producer")
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Executive launch deck and collateral" : routed.Text.Trim();
    var outline = await Brain.Get<ILLM>().Ask(
        $"Create a 4-slide executive presentation outline and print collateral brief for: {brief}",
        "You are @deck-producer. Structure clear slide titles with warm DESIGN.md styling (#C96442 / #5C564F).",
        cancellationToken: ct);

    var engine = Brain.Get<IArtCraftEngine>("apps/artcraft-engine");
    var deckParams = JsonSerializer.Serialize(
        new { theme = "warm-stone", aspect = "16:9", accent = "#C96442", ink = "#5C564F", outline },
        JsonSerializerOptions.Web);

    var deckOutcome = await engine.Execute("deckcraft", "deck.applyMasterTheme", deckParams, "/work/q4-keynote.pptx", "mcp");
    var layoutOutcome = await engine.Execute("designcraft", "layout.preflightExport", "{\"profile\":\"PDF/X-4\",\"bleedMm\":3}", "/work/annual-report.dcproj", "mcp");
    var pdfOutcome = await engine.Execute("pdfcraft", "pdf.optimizeAndOcr", "{\"dpi\":300,\"compressImages\":true}", "/work/contract.pdf", "mcp");

    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
        "deck-producer",
        $"Executive collateral compiled for \"{brief}\" ({outline}): Deck ({deckOutcome.OutputDocument}), Press Layout ({layoutOutcome.OutputDocument}), PDF Package ({pdfOutcome.OutputDocument}).",
        ct: ct);
}
