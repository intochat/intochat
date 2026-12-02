using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

// @deck-producer: executive presentations and print/PDF collateral via DeckCraft, DesignCraft, and PdfCraft.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("deck-producer" or "deck"))
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Executive launch deck and collateral" : routed.Text.Trim();
    var conversation = Brain.Get<IConversation>(IConversation.KeyOf(routed.Id));
    var engine = Brain.Get<IArtCraftEngine>("apps/artcraft-engine");

    var deckOutcome = await engine.Execute("deckcraft", "deck.applyMasterTheme", "{\"theme\":\"fluent-dark\",\"aspect\":\"16:9\"}", "/work/q4-keynote.pptx", "mcp");
    var layoutOutcome = await engine.Execute("designcraft", "layout.preflightExport", "{\"profile\":\"PDF/X-4\",\"bleedMm\":3}", "/work/annual-report.dcproj", "mcp");
    var pdfOutcome = await engine.Execute("pdfcraft", "pdf.optimizeAndOcr", "{\"dpi\":300,\"compressImages\":true}", "/work/contract.pdf", "mcp");

    await conversation.PostReply(
        "deck-producer",
        $"Executive collateral compiled for \"{brief}\": Deck ({deckOutcome.OutputDocument}), Press Layout ({layoutOutcome.OutputDocument}), PDF Package ({pdfOutcome.OutputDocument}).",
        ct: ct);
}
