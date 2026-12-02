using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

// @creative-director: reacts to creative campaign requests, decomposes briefs into
// visual, motion, and executive deck deliverables, and coordinates review.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("creative-studio" or "creative-director" or "director"))
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text)
        ? "Create an integrated multi-channel creative campaign."
        : routed.Text.Trim();

    var conversationKey = IConversation.KeyOf(routed.Id);
    var conversation = Brain.Get<IConversation>(conversationKey);

    await Brain.Publish(
        new ExperienceRequestRouted(routed.Id, routed.EntryId, "brand-designer", $"[Visual Identity & Moodboard] {brief}"),
        ct);
    await Brain.Publish(
        new ExperienceRequestRouted(routed.Id, routed.EntryId, "motion-director", $"[Motion Cut, Grading & Audio] {brief}"),
        ct);
    await Brain.Publish(
        new ExperienceRequestRouted(routed.Id, routed.EntryId, "deck-producer", $"[Executive Deck & PDF Collateral] {brief}"),
        ct);

    if (Brain.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Key) is { } files)
    {
        var briefMarkdown = $"# Creative Campaign Brief\n\n{brief}\n\n## Workstreams\n- @brand-designer: Visual identity, PhotoCraft hero raster, VectorCraft mark & Markdraw moodboard\n- @motion-director: FilmCraft edit, Lumetri color pass, SoundCraft mastering\n- @deck-producer: DeckCraft keynote slides & PdfCraft collateral\n";
        await files.Write("/work/creative-campaign-brief.md", System.Text.Encoding.UTF8.GetBytes(briefMarkdown));
    }

    await conversation.PostReply(
        "creative-director",
        $"Decomposed creative brief \"{brief}\" into 3 parallel studio tracks (@brand-designer, @motion-director, @deck-producer) and saved /work/creative-campaign-brief.md for review.",
        ct: ct);
}
